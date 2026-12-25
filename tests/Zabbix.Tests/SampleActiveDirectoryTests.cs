// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.DirectoryServices.Protocols;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WindowsHostDiscovery;

namespace Community.Zabbix.Tests;

/// <summary>
/// The WindowsHostDiscovery sample's reader (samples/WindowsHostDiscovery/ActiveDirectory.cs) on a real domain, when the
/// environment names one: a full read, then the changes to a computer account the test creates, disables and deletes.
/// </summary>
public sealed class SampleActiveDirectoryTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task A_domain_the_environment_names_answers_every_computer_and_then_only_what_changed()
    {
        string? domain = Environment.GetEnvironmentVariable("ZABBIX_TEST_AD_DOMAIN");
        Assert.SkipUnless(OperatingSystem.IsWindows() && domain is { Length: > 0 },
            "Set ZABBIX_TEST_AD_DOMAIN to a domain or a controller where this account may create a computer, on Windows (docs/TESTING.md).");
        var directory = new ActiveDirectory(Options.Create(new DiscoveryOptions { Domain = domain! }), NullLogger<ActiveDirectory>.Instance);
        var known = new KnownComputers();

        DirectoryRead full = await directory.ReadAsync(true, Cancel);
        known.Apply(full);
        Assert.True(full.IsFull);
        Assert.Contains(known.All.Values, computer => computer is { IsEnabled: true, Name.Length: > 0, DnsName.Length: > 0, OperatingSystem.Length: > 0 });
        int before = known.All.Count;
        TestContext.Current.TestOutputHelper?.WriteLine($"Full read: {before} computer(s).");

        using LdapConnection connection = Connect(domain!);
        var root = (SearchResponse)connection.SendRequest(new SearchRequest(string.Empty, "(objectClass=*)", SearchScope.Base, "defaultNamingContext"));
        string name = $"ZBXTEST-{RandomNumberGenerator.GetHexString(6)}";
        string unit = Environment.GetEnvironmentVariable("ZABBIX_TEST_AD_UNIT") is { Length: > 0 } named ? named : "CN=Computers";
        string dn = $"CN={name},{unit},{root.Entries[0].Attributes["defaultNamingContext"][0]}";
        // 4128: a workstation's account that needs no password yet. 4130 is the same one, disabled.
        connection.SendRequest(new AddRequest(dn, new DirectoryAttribute("objectClass", "computer"),
            new DirectoryAttribute("sAMAccountName", name + "$"), new DirectoryAttribute("userAccountControl", "4128")));
        bool exists = true;
        try
        {
            DirectoryRead added = await directory.ReadAsync(false, Cancel);
            known.Apply(added);
            Assert.False(added.IsFull);
            Computer computer = Assert.Single(known.All.Values, computer => computer.Name == name);
            Assert.True(computer.IsEnabled);
            Assert.Equal(dn, computer.DistinguishedName, ignoreCase: true);

            connection.SendRequest(new ModifyRequest(dn, DirectoryAttributeOperation.Replace, "userAccountControl", "4130"));
            DirectoryRead disabled = await directory.ReadAsync(false, Cancel);
            known.Apply(disabled);
            Assert.False(disabled.IsFull);
            Assert.DoesNotContain("name", Assert.Single(disabled.Changes, change => change.Id == computer.Id).Attributes.Keys, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(computer with { IsEnabled = false }, known.All[computer.Id]);

            connection.SendRequest(new DeleteRequest(dn));
            exists = false;
            DirectoryRead deleted = await directory.ReadAsync(false, Cancel);
            known.Apply(deleted);
            // An account that may not see deleted objects isn't told, and the sample's next full read finds it instead.
            TestContext.Current.TestOutputHelper?.WriteLine($"Deletion seen incrementally: {!known.All.ContainsKey(computer.Id)}.");
            known.Apply(await directory.ReadAsync(true, Cancel));
            Assert.DoesNotContain(computer.Id, known.All.Keys);
        }
        finally
        {
            if (exists) connection.SendRequest(new DeleteRequest(dn));
        }
    }

    [SupportedOSPlatform("windows")]
    private static LdapConnection Connect(string server)
    {
        var connection = new LdapConnection(new LdapDirectoryIdentifier(server, 389), null, AuthType.Negotiate) { Timeout = TimeSpan.FromSeconds(20) };
        connection.SessionOptions.ProtocolVersion = 3;
        connection.SessionOptions.Signing = true;
        connection.SessionOptions.Sealing = true;
        connection.Bind();
        return connection;
    }
}
