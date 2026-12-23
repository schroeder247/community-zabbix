// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using WindowsHostDiscovery;

namespace Community.Zabbix.Tests;

/// <summary>
/// The WindowsHostDiscovery sample (samples/WindowsHostDiscovery), on every system: how it remembers what an incremental read
/// leaves out, what it plans for each way a computer and a host can differ, what it sends, and that its loop outlives a
/// failure. Active Directory itself, the service and the token file need a domain and Windows, and aren't reached here.
/// </summary>
public sealed class SampleWindowsHostDiscoveryTests
{
    private static readonly Guid Web = new("0b9f6b0e-6a0c-4c53-9a3f-3f0d5a1c7e01");
    private static readonly Guid Sql = new("0b9f6b0e-6a0c-4c53-9a3f-3f0d5a1c7e02");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static Computer WebComputer { get; } = new(Web, "WEB-01", "CN=WEB-01,OU=Web,OU=Servers,DC=corp,DC=example", "web-01.corp.example", "Windows Server 2025");

    private static ZabbixHost WebHost { get; } = Host(10, "WEB-01", "Active Directory/Servers/Web", "web-01.corp.example", (HostPlan.IdTag, $"{Web}"), (HostPlan.OperatingSystemTag, "Windows Server 2025"));

    [Theory]
    [InlineData("CN=A,OU=Web,OU=Servers,DC=corp,DC=example", "Servers/Web")]
    [InlineData("CN=A,CN=Computers,DC=corp,DC=example", "Computers")]
    [InlineData(@"CN=A,OU=Web\, front,DC=corp,DC=example", "Web, front")]
    [InlineData(@"CN=A,OU=R\C3\A9seau,DC=corp,DC=example", "Réseau")]
    [InlineData("CN=A,OU=Dev/Test,DC=corp,DC=example", "Dev_Test")]
    public void A_computer_s_units_become_a_nested_group(string distinguishedName, string path)
        => Assert.Equal(path, new Computer(Web, "A", distinguishedName).Path);

    [Fact]
    public void A_computer_in_no_unit_is_in_the_root_group()
        => Assert.Equal("Active Directory", HostPlan.GroupOf(WebComputer with { DistinguishedName = "CN=WEB-01,DC=corp,DC=example" }, new()));

    [Fact]
    public void An_incremental_read_changes_only_the_attributes_it_names()
    {
        var known = new KnownComputers();
        known.Apply(new(true, [Change(Web, WebComputer.DistinguishedName, ("name", "WEB-01"), ("dNSHostName", "web-01.corp.example"), ("operatingSystem", "Windows Server 2025"), ("userAccountControl", "4096"))]));
        Assert.Equal(WebComputer, known.All[Web]);

        known.Apply(new(false, [Change(Web, WebComputer.DistinguishedName, ("operatingSystem", null), ("userAccountControl", "4098"))]));
        Assert.Equal(WebComputer with { OperatingSystem = null, IsEnabled = false }, known.All[Web]);

        known.Apply(new(false, []));
        Assert.Single(known.All);
        known.Apply(new(false, [new(Web, @"CN=WEB-01\0ADEL:x,CN=Deleted Objects,DC=corp,DC=example", true, new Dictionary<string, string?>())]));
        Assert.Empty(known.All);
    }

    [Fact]
    public void A_full_read_forgets_the_computers_it_does_not_name()
    {
        var known = new KnownComputers();
        known.Apply(new(true, [Change(Web, WebComputer.DistinguishedName, ("name", "WEB-01"))]));
        known.Apply(new(true, [Change(Sql, "CN=SQL-01,DC=corp,DC=example", ("name", "SQL-01"))]));
        Assert.Equal([Sql], known.All.Keys);
    }

    [Fact]
    public void A_host_that_matches_its_computer_needs_nothing()
    {
        HostPlan plan = HostPlan.Make([WebComputer], [WebHost], new());
        Assert.Empty(plan.Create);
        Assert.Empty(plan.Update);
    }

    [Fact]
    public void A_computer_gets_a_host_once_it_is_enabled_and_joined_and_in_a_unit_that_is_wanted()
    {
        var options = new DiscoveryOptions { OrganizationalUnits = { "ou=servers,dc=corp,dc=example" } };
        Computer[] computers =
        [
            WebComputer,
            WebComputer with { Id = Guid.NewGuid(), Name = "STAGED", DnsName = null },
            WebComputer with { Id = Guid.NewGuid(), Name = "OFF", IsEnabled = false },
            WebComputer with { Id = Guid.NewGuid(), Name = "PC-01", DistinguishedName = "CN=PC-01,OU=Workstations,DC=corp,DC=example" },
        ];
        Assert.Equal(["WEB-01"], HostPlan.Make(computers, [], options).Create.Select(computer => computer.Name));
    }

    [Fact]
    public void A_renamed_and_moved_computer_keeps_its_host()
    {
        Computer moved = WebComputer with { Name = "WEB-02", DnsName = "web-02.corp.example", DistinguishedName = "CN=WEB-02,OU=Servers,DC=corp,DC=example" };
        HostUpdate update = Assert.Single(HostPlan.Make([moved], [WebHost], new()).Update);
        Assert.Equal(("WEB-02", "web-02.corp.example", "Active Directory/Servers", null), (update.HostName, update.DnsName, update.Group, update.Status));
        Assert.Empty(update.Tags);
    }

    [Fact]
    public void A_disabled_account_disables_its_host_and_an_enabled_one_enables_only_what_the_service_disabled()
    {
        HostUpdate off = Assert.Single(HostPlan.Make([WebComputer with { IsEnabled = false }], [WebHost], new()).Update);
        Assert.Equal(ZabbixHostStatus.Disabled, off.Status);
        Assert.Equal("account disabled", off.Tags[HostPlan.DisabledTag]);

        ZabbixHost disabledByOperator = WebHost with { Status = ZabbixHostStatus.Disabled };
        Assert.Empty(HostPlan.Make([WebComputer], [disabledByOperator], new()).Update);
        Assert.Empty(HostPlan.Make([WebComputer with { IsEnabled = false }], [disabledByOperator], new()).Update);

        ZabbixHost disabledByService = disabledByOperator with { Tags = [.. WebHost.Tags!, new() { Tag = HostPlan.DisabledTag, Value = "account disabled" }] };
        HostUpdate on = Assert.Single(HostPlan.Make([WebComputer], [disabledByService], new()).Update);
        Assert.Equal(ZabbixHostStatus.Enabled, on.Status);
        Assert.Null(on.Tags[HostPlan.DisabledTag]);
    }

    [Fact]
    public void A_missing_computer_s_host_is_disabled_unless_too_many_are_missing()
    {
        HostUpdate update = Assert.Single(HostPlan.Make([], [WebHost], new()).Update);
        Assert.Equal((ZabbixHostStatus.Disabled, "computer missing"), (update.Status, update.Tags[HostPlan.DisabledTag]));

        HostPlan plan = HostPlan.Make([], [WebHost, WebHost with { HostName = "SQL-01" }], new() { MaxMissing = 1 });
        Assert.Empty(plan.Update);
        Assert.Equal(2, plan.Withheld.Count);
    }

    [Fact]
    public void A_machine_installed_again_under_its_name_takes_over_its_host()
    {
        HostPlan plan = HostPlan.Make([WebComputer with { Id = Sql }], [WebHost], new());
        Assert.Empty(plan.Create);
        Assert.Equal($"{Sql}", Assert.Single(plan.Update).Tags[HostPlan.IdTag]);
    }

    [Fact]
    public async Task An_update_sends_the_groups_and_tags_of_others_back()
    {
        ZabbixHost host = WebHost with
        {
            Tags = [.. WebHost.Tags!, new() { Tag = "team", Value = "web" }],
            HostGroups = [.. WebHost.HostGroups!, new() { GroupId = 7, Name = "On call" }],
        };
        FakeZabbixApi api = Api(host).Reply(ZabbixApiMethod.HostUpdate, JsonElement.Parse("""{"hostids":["10"]}"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        await Sync(zabbix, new()).RunAsync([WebComputer with { DistinguishedName = "CN=WEB-01,OU=Servers,DC=corp,DC=example", OperatingSystem = null }], Cancel);

        JsonElement sent = api.Calls.Single(call => call.Method == ZabbixApiMethod.HostUpdate).Parameters;
        if (sent.ValueKind == JsonValueKind.Array) sent = sent[0];
        Assert.Equal(["50", "7"], sent.GetProperty("groups").EnumerateArray().Select(group => group.GetProperty("groupid").ToString()));
        Assert.Equal([HostPlan.IdTag, "team"], sent.GetProperty("tags").EnumerateArray().Select(tag => tag.GetProperty("tag").GetString()));
        Assert.False(sent.TryGetProperty("interfaces", out _));
        Assert.False(sent.TryGetProperty("status", out _));
    }

    [Fact]
    public async Task A_dry_run_only_reads()
    {
        FakeZabbixApi api = Api();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();
        await Sync(zabbix, new() { DryRun = true }).RunAsync([WebComputer], Cancel);
        Assert.DoesNotContain(api.Calls, call => call.Method != ZabbixApiMethod.HostGet);
    }

    [Fact]
    public async Task A_host_the_server_refuses_is_logged_and_does_not_fail_the_pass()
    {
        FakeZabbixApi api = Api().ReplyError(ZabbixApiMethod.HostCreate, -32602, "Invalid params.", "Host with the same name \"WEB-01\" already exists.");
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();
        var log = new FakeLogger<HostSync>();

        await new HostSync(zabbix, Options.Create(new DiscoveryOptions()), log).RunAsync([WebComputer], Cancel);

        FakeLogRecord record = Assert.Single(log.Collector.GetSnapshot());
        Assert.Equal((102, LogLevel.Warning), (record.Id.Id, record.Level));
        Assert.Contains("already exists", record.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_loop_tries_a_failed_pass_again_though_the_directory_has_nothing_new()
    {
        int reads = 0;
        FakeZabbixApi api = Api().Reply(ZabbixApiMethod.HostCreate, JsonElement.Parse("""{"hostids":["11"]}"""))
            .Reply(ZabbixApiMethod.HostGet, _ => reads++ == 0 ? throw new InvalidOperationException("away") : Array.Empty<ZabbixHost>());
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();
        var time = new FakeTimeProvider();
        var log = new FakeLogger<DiscoveryService>();
        var hosts = new FakeLogger<HostSync>();
        using var service = new DiscoveryService(new OneRead(), new HostSync(zabbix, Options.Create(new DiscoveryOptions()), hosts), Options.Create(new DiscoveryOptions()), time, log);

        await service.StartAsync(Cancel);
        await LoggedAsync(log, 121);            // the first pass failed
        time.Advance(TimeSpan.FromMinutes(1));
        await LoggedAsync(hosts, 100);          // the second one created the host

        await service.StopAsync(Cancel);
    }

    private static async Task LoggedAsync<T>(FakeLogger<T> log, int eventId)
    {
        await foreach (FakeLogRecord record in log.Collector.GetLogsAsync(Cancel))
            if (record.Id.Id == eventId) return;
    }

    private static HostSync Sync(ZabbixClient zabbix, DiscoveryOptions options) => new(zabbix, Options.Create(options), new FakeLogger<HostSync>());

    private static FakeZabbixApi Api(params ZabbixHost[] hosts) => new FakeZabbixApi()
        .Reply(ZabbixApiMethod.HostGet, hosts)
        .Reply(ZabbixApiMethod.HostGroupGet, Array.Empty<ZabbixHostGroup>())
        .Reply(ZabbixApiMethod.HostGroupCreate, JsonElement.Parse("""{"groupids":["50"]}"""));

    private static ComputerChange Change(Guid id, string distinguishedName, params (string Name, string? Value)[] attributes)
        => new(id, distinguishedName, false, attributes.ToDictionary(attribute => attribute.Name, attribute => attribute.Value));

    private static ZabbixHost Host(ulong id, string name, string group, string dns, params (string Tag, string Value)[] tags) => new()
    {
        HostId = id,
        HostName = name,
        Status = ZabbixHostStatus.Enabled,
        HostGroups = [new() { GroupId = 5, Name = group }],
        Interfaces = [new() { InterfaceId = 1, Type = ZabbixInterfaceType.Agent, Main = ZabbixInterfacePriority.Primary, UseIP = ZabbixHostInterfaceUseIP.Dns, Dns = dns }],
        Tags = [.. tags.Select(tag => new ZabbixTag { Tag = tag.Tag, Value = tag.Value })],
    };

    // Every computer once, and nothing new after that.
    private sealed class OneRead : IComputerDirectory
    {
        public Task<DirectoryRead> ReadAsync(bool full, CancellationToken cancellationToken) => Task.FromResult(full
            ? new DirectoryRead(true, [Change(Web, WebComputer.DistinguishedName, ("name", "WEB-01"), ("dNSHostName", "web-01.corp.example"), ("userAccountControl", "4096"))])
            : new DirectoryRead(false, []));
    }
}
