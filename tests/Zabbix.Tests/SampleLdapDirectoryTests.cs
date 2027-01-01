// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using LdapDirectory;

namespace Community.Zabbix.Tests;

/// <summary>
/// The LdapDirectory sample (samples/LdapDirectory), the platform demonstration. Its provider on every system, with entries
/// of the test's: the shipped searches load and pass their checks, a simple bind needs an encrypted connection, a key names
/// a search and never carries a filter, an attribute becomes a macro, and a host without libldap says so. The replication
/// key answers, off Windows, in the bundled items' words, and on Windows says what it needs. A real directory when the
/// environment names one.
/// </summary>
public sealed class SampleLdapDirectoryTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static LdapSettings Shipped { get; } = LdapSettings.Load(Path.Combine(AppContext.BaseDirectory, "searches.json"));

    [Theory]
    [InlineData(null, "127.0.0.1")]
    [InlineData("10.0.0.10", "10.0.0.10")]
    [InlineData("fd00::10", "fd00::10")]
    [InlineData("zbx-server-01", "zbx-server-01")]
    public async Task The_program_s_agent_builds_for_the_server_s_address_or_name_and_for_this_machine_without_one(string? server, string peer)
    {
        // Program.cs's chain, built and never run, so nothing listens: ZABBIX_SERVER is the one peer.
        await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder("dc-monitor")
            .AllowServer(server)
            .AddItems(new DirectoryItems(Shipped, LdapSearcher.For(Shipped)))
            .Build();

        Assert.Equal([peer], agent.Options.AllowedPeers);
    }

    [Fact]
    public void The_sample_s_searches_load_and_pass_their_checks()
    {
        Assert.Null(Shipped.Problem());
        Assert.Equal(["disabledAccounts", "domainControllers", "lockedAccounts"], Shipped.Searches.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(SearchScope.OneLevel, Shipped.Searches["domainControllers"].Scope);
        Assert.Equal(SearchScope.Subtree, Shipped.Searches["lockedAccounts"].Scope);
        Assert.False(Shipped.Replication);
    }

    [Theory]
    [InlineData("", 636, true, false, "", 500, "Set server to the directory's host name.")]
    [InlineData("dc01", 389, false, false, "zabbix", 500, "A simple bind sends its password in the clear: set secureSocketLayer or startTls.")]
    [InlineData("dc01", 636, true, true, "", 500, "Set secureSocketLayer or startTls, not both.")]
    [InlineData("dc01", 636, true, false, "", 0, "Set pageSize from 1 to 1000.")]
    public void Settings_that_would_bind_in_the_clear_or_can_t_work_are_refused(string server, int port, bool ssl, bool startTls, string user, int pageSize, string problem)
    {
        var settings = new LdapSettings { Server = server, Port = port, SecureSocketLayer = ssl, StartTls = startTls, UserName = user, PageSize = pageSize };

        Assert.Equal(problem, settings.Problem());
        Assert.Equal(OperatingSystem.IsWindows() ? null : "startTls works on Windows only: set secureSocketLayer, and the port to 636.",
            (settings with { Server = "dc01", SecureSocketLayer = false, StartTls = true, PageSize = 500 }).Problem());
    }

    [Theory]
    [InlineData("sAMAccountName", "{#SAMACCOUNTNAME}")]
    [InlineData("dNSHostName", "{#DNSHOSTNAME}")]
    [InlineData("msDS-UserPasswordExpiryTimeComputed", "{#MSDS_USERPASSWORDEXPIRYTIMECOMPUTED}")]
    public void An_attribute_s_macro_is_its_name_in_upper_case(string attribute, string macro)
        => Assert.Equal(macro, DirectoryItems.Macro(attribute));

    [Fact]
    public async Task A_search_answers_its_count_and_its_entries_as_discovery_rows()
    {
        List<(LdapSearch Search, bool Count)> asked = [];
        var items = new DirectoryItems(Shipped, (search, count) =>
        {
            lock (asked) asked.Add((search, count));
            return
            [
                new("CN=DC01,OU=Domain Controllers,DC=example,DC=com", [("dNSHostName", "dc01.example.com"), ("operatingSystem", "Windows Server 2025 Datacenter")]),
                new("CN=DC02,OU=Domain Controllers,DC=example,DC=com", [("dNSHostName", "dc02.example.com")]),
            ];
        });

        ZabbixAgentAnswer count = await items.GetValueAsync(ZabbixItemKey.Parse("ldap.count[domainControllers]"), Cancel);
        ZabbixAgentAnswer discovery = await items.GetValueAsync(ZabbixItemKey.Parse("ldap.discovery[domainControllers]"), Cancel);

        Assert.Equal("2", count.Value);
        Assert.Equal([(Shipped.Searches["domainControllers"], true), (Shipped.Searches["domainControllers"], false)], asked);
        IReadOnlyDictionary<string, string>[] rows = [.. ZabbixDiscovery.Parse(discovery.Value!)];
        Assert.Equal("CN=DC01,OU=Domain Controllers,DC=example,DC=com", rows[0]["{#DN}"]);
        Assert.Equal("dc01.example.com", rows[0]["{#DNSHOSTNAME}"]);
        Assert.Equal("Windows Server 2025 Datacenter", rows[0]["{#OPERATINGSYSTEM}"]);
        Assert.False(rows[1].ContainsKey("{#OPERATINGSYSTEM}"));
    }

    [Theory]
    [InlineData("ldap.count[(objectClass=*)]", "No search is named (objectClass=*). searches.json names disabledAccounts, domainControllers, lockedAccounts.")]
    [InlineData("ldap.discovery[admins]", "No search is named admins. searches.json names disabledAccounts, domainControllers, lockedAccounts.")]
    [InlineData("ldap.count", "The key takes the name of a search in searches.json: ldap.count[lockedAccounts].")]
    public async Task A_key_names_a_search_and_never_carries_a_filter(string key, string error)
    {
        int searches = 0;
        var items = new DirectoryItems(Shipped, (_, _) =>
        {
            Interlocked.Increment(ref searches);
            return [];
        });

        ZabbixAgentAnswer answer = await items.GetValueAsync(ZabbixItemKey.Parse(key), Cancel);

        Assert.Equal(error, answer.Error);
        Assert.Equal(0, searches);
    }

    [Fact]
    public async Task A_host_without_libldap_says_so()
    {
        // What System.DirectoryServices.Protocols throws where libldap can't be loaded: the library, or its type's initializer.
        var missing = new DirectoryItems(Shipped, (_, _) => throw new DllNotFoundException("libldap"));
        var uninitialized = new DirectoryItems(Shipped, (_, _) => throw new TypeInitializationException("Interop.Ldap", new DllNotFoundException("libldap")));

        Assert.Equal("OpenLDAP's libldap isn't installed on this host.", (await missing.GetValueAsync(ZabbixItemKey.Parse("ldap.count[lockedAccounts]"), Cancel)).Error);
        Assert.Equal("OpenLDAP's libldap isn't installed on this host.", (await uninitialized.GetValueAsync(ZabbixItemKey.Parse("ldap.count[lockedAccounts]"), Cancel)).Error);
    }

    [Fact]
    public void What_the_file_leaves_out_keeps_its_default()
        => Assert.Equal(new LdapSettings { Server = "dc01", Searches = null! },
            JsonSerializer.Deserialize("""{"server":"dc01"}""", LdapJson.Default.LdapSettings)! with { Searches = null! });

    [Fact]
    public async Task A_refused_connection_says_why()
    {
        var items = new DirectoryItems(Shipped, (_, _) => throw new LdapException(91, "The connection cannot be established. ", "TLS: hostname does not match name in peer certificate"));

        Assert.Equal("The connection cannot be established. TLS: hostname does not match name in peer certificate",
            (await items.GetValueAsync(ZabbixItemKey.Parse("ldap.count[lockedAccounts]"), Cancel)).Error);
    }

    [Fact]
    public async Task Off_Windows_the_replication_key_says_which_system_answers_it_in_the_bundled_items_words()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows answers the key.");
        var items = new DirectoryItems(Shipped with { Replication = true }, (_, _) => []);

        ZabbixAgentAnswer answer = await items.GetValueAsync(ZabbixItemKey.Parse("ad.replication.failures[dc01.example.com]"), Cancel);

        Assert.Equal($"Answered on Windows only; this agent runs on {ZabbixPlatform.Running}.", answer.Error);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task On_Windows_the_replication_key_needs_the_setting_and_a_domain()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Replication is Windows'.");
        ZabbixItemKey key = ZabbixItemKey.Parse("ad.replication.failures[localhost]");

        ZabbixAgentAnswer off = await new DirectoryItems(Shipped, (_, _) => []).GetValueAsync(key, Cancel);
        // A runner outside a domain: the agent answers it isn't supported, with Windows' reason or, if Windows takes longer
        // than the check's deadline to give one, with the deadline's.
        ZabbixAgentAnswer outside = await new ZabbixItemDictionary().Add(new DirectoryItems(Shipped with { Replication = true }, (_, _) => []))
            .AnswerAsync(key, TimeSpan.FromSeconds(5), Cancel);

        Assert.Equal("Replication is off: set replication to true in searches.json, on a member of the domain.", off.Error);
        Assert.False(outside.IsSupported);
        Assert.False(string.IsNullOrEmpty(outside.Error));
    }

    [Fact]
    public async Task A_directory_the_environment_names_answers_every_search()
    {
        string? path = Environment.GetEnvironmentVariable("ZABBIX_TEST_LDAP");
        Assert.SkipUnless(path is { Length: > 0 }, "Set ZABBIX_TEST_LDAP to a searches.json for a directory, and ZABBIX_LDAP_PASSWORD for its simple bind (docs/TESTING.md).");
        LdapSettings settings = LdapSettings.Load(path!);
        Assert.Null(settings.Problem());
        var items = new DirectoryItems(settings, LdapSearcher.For(settings));

        foreach (string search in settings.Searches.Keys)
        {
            ZabbixAgentAnswer count = await items.GetValueAsync(ZabbixItemKey.Parse($"ldap.count[{search}]"), Cancel);
            Assert.True(long.TryParse(count.Value, NumberStyles.None, CultureInfo.InvariantCulture, out _), $"{search}: {count.Error}");
        }
    }
}
