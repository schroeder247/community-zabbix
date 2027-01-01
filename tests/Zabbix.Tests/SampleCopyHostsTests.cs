// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.Testing;
using CopyHosts;

namespace Community.Zabbix.Tests;

/// <summary>
/// The CopyHosts sample (samples/CopyHosts) over the testing package's API fake: a copy is never copied again, the import
/// names only the copies, both counts of a host come from their own call, and a push sends again only what was refused.
/// </summary>
public sealed class SampleCopyHostsTests
{
    private const string Refusal = "No permissions to referred object or it does not exist.";

    private static readonly ZabbixHost[] s_hosts = [new() { HostId = 1, HostName = "web-01" }, new() { HostId = 2, HostName = "db-01" }];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static ZabbixClient Client(FakeZabbixApi api) => ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

    private static ZabbixValue[] Values()
        => [new("web-01-copy", "app.requests", 12, DateTimeOffset.UnixEpoch), new("web-01-copy", "app.requests", 7, DateTimeOffset.UnixEpoch.AddMinutes(5))];

    [Theory]
    [InlineData(false, "web-01")]
    [InlineData(true, "web-01-copy")]
    public async Task A_group_s_hosts_are_its_sources_or_their_copies(bool copies, string expected)
    {
        FakeZabbixApi api = new FakeZabbixApi()
            .On("hostgroup.get", """[{"groupid":"4","name":"SDK samples"}]""")
            .On("host.get", """[{"hostid":"1","host":"web-01"},{"hostid":"3","host":"web-01-copy"}]""");
        await using ZabbixClient zabbix = Client(api);

        List<ZabbixHost> found = await new GroupCopy(zabbix, TimeProvider.System).FindAsync("SDK samples", copies, Cancel);

        Assert.Equal(expected, Assert.Single(found).HostName);
    }

    [Fact]
    public async Task A_group_that_does_not_exist_has_no_hosts()
    {
        FakeZabbixApi api = new FakeZabbixApi().On("hostgroup.get", "[]");
        await using ZabbixClient zabbix = Client(api);

        Assert.Empty(await new GroupCopy(zabbix, TimeProvider.System).FindAsync("SDK samples", copies: false, Cancel));
        Assert.Empty(api.ParamsOf("host.get"));
    }

    [Fact]
    public async Task The_import_has_every_host_under_its_copy_s_name_with_its_secrets()
    {
        const string export = """{"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01","name":"web-01","ipmi_password":"s3cret"},{"host":"db-01","name":"db-01"}]}}""";
        FakeZabbixApi api = new FakeZabbixApi()
            .On("configuration.export", JsonSerializer.Serialize(export))
            .On("configuration.import", "true");
        await using ZabbixClient zabbix = Client(api);
        var copy = new GroupCopy(zabbix, TimeProvider.System);

        ZabbixConfigurationDocument document = await copy.ExportAsync(s_hosts, Cancel);
        await copy.ImportAsync(document, s_hosts, Cancel);

        using JsonDocument imported = JsonDocument.Parse(Assert.Single(api.ParamsOf("configuration.import")).GetProperty("source").GetString()!);
        JsonElement[] hosts = [.. imported.RootElement.GetProperty("zabbix_export").GetProperty("hosts").EnumerateArray()];
        Assert.Equal(["web-01-copy", "db-01-copy"], hosts.Select(host => host.GetProperty("host").GetString()));
        Assert.Equal("s3cret", hosts[0].GetProperty("ipmi_password").GetString());
    }

    [Fact]
    public async Task Each_host_is_counted_beside_its_copy()
    {
        FakeZabbixApi api = new FakeZabbixApi().On("item.get", parameters => parameters.GetProperty("host").GetString() switch
        {
            "web-01" => "\"4\"",
            "web-01-copy" => "\"3\"",
            _ => "\"1\"",
        });
        await using ZabbixClient zabbix = Client(api);

        List<ItemCount> counts = await new GroupCopy(zabbix, TimeProvider.System).CountItemsAsync(s_hosts, Cancel);

        Assert.Equal([new ItemCount("web-01", 4, 3), new ItemCount("db-01", 1, 1)], counts);
    }

    [Fact]
    public async Task Only_a_refused_value_is_sent_again()
    {
        int calls = 0;
        FakeZabbixApi api = new FakeZabbixApi().On("history.push", _ => ++calls == 1
            ? $$"""{"response":"success","data":[{"itemid":7},{"error":"{{Refusal}}"}]}"""
            : """{"response":"success","data":[{"itemid":7}]}""");
        await using ZabbixClient zabbix = Client(api);

        List<ZabbixValue> refused = await new GroupCopy(zabbix, TimeProvider.System).PushAsync(Values(), attempts: 3, TimeSpan.Zero, Cancel);

        Assert.Empty(refused);
        JsonElement[] sent = [.. api.ParamsOf("history.push")];
        Assert.Equal([2, 1], sent.Select(call => call.GetArrayLength()));
        Assert.Equal("7", sent[1][0].GetProperty("value").GetString());
    }

    [Fact]
    public async Task A_value_refused_every_time_is_returned_after_the_last_attempt()
    {
        FakeZabbixApi api = new FakeZabbixApi().On("history.push",
            $$"""{"response":"success","data":[{"error":"{{Refusal}}"},{"error":"{{Refusal}}"}]}""");
        await using ZabbixClient zabbix = Client(api);

        List<ZabbixValue> refused = await new GroupCopy(zabbix, TimeProvider.System).PushAsync(Values(), attempts: 2, TimeSpan.Zero, Cancel);

        Assert.Equal(2, refused.Count);
        Assert.Equal(2, api.ParamsOf("history.push").Count());
    }
}
