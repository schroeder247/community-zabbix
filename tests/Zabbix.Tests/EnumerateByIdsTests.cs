// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// ADR 0033: a get with no moving filter pages by its ids. The first <c>.get</c> reads only the ids the parameters
/// select, sorted as they say (by the id when they say nothing) and capped by their limit; each page after it is the same
/// get with the next 5,000 of those ids, its selects and output, unsorted and unlimited, put back in the ids' order.
/// </summary>
public sealed class EnumerateByIdsTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record Api(ZabbixClient Zabbix, FakeZabbixApi Script, ServiceProvider Provider) : IDisposable
    {
        public void Dispose() => Provider.Dispose();
    }

    private static Api Build(Func<FakeZabbixApi, FakeZabbixApi> script)
    {
        var services = new ServiceCollection();
        FakeZabbixApi fake = script(new FakeZabbixApi());
        services.AddSingleton(fake);
        services.AddZabbixClient().Configure(options => { options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"); options.ApiToken = "tok"; });
        services.AddZabbixClient().UseFakeApi(fake);
        ServiceProvider provider = services.BuildValidated();
        return new Api(provider.GetRequiredService<ZabbixClient>(), provider.GetRequiredService<FakeZabbixApi>(), provider);
    }

    private static bool IdsOnly(JsonElement parameters)
        => parameters.TryGetProperty("output", out JsonElement output) && output.ValueKind == JsonValueKind.Array && output.GetArrayLength() == 1 && output[0].GetString() == "hostid";

    private static List<ulong> HostIds(JsonElement parameters)
        => parameters.TryGetProperty("hostids", out JsonElement ids) ? [.. ids.EnumerateArray().Select(id => ulong.Parse(id.ValueKind == JsonValueKind.String ? id.GetString()! : id.GetRawText(), CultureInfo.InvariantCulture))] : [];

    // host.get over hosts 1 to count, named so a sort by name runs backwards; a page answers its ids in reverse, as a server may
    private static string Hosts(JsonElement parameters, int count, Func<ulong, bool>? exists = null)
    {
        exists ??= _ => true;
        var rows = new StringBuilder("[");
        bool first = true;
        if (IdsOnly(parameters))
        {
            bool byName = parameters.TryGetProperty("sortfield", out JsonElement sort) && sort.GetRawText().Contains("\"name\"", StringComparison.Ordinal);
            long limit = parameters.TryGetProperty("limit", out JsonElement l) ? l.GetInt64() : long.MaxValue;
            IEnumerable<ulong> ids = Enumerable.Range(1, count).Select(id => (ulong)id);
            if (byName) ids = ids.Reverse();
            foreach (ulong id in ids.Take((int)Math.Min(limit, int.MaxValue)))
            {
                rows.Append(first ? "" : ",").Append(CultureInfo.InvariantCulture, $$"""{"hostid":"{{id}}"}""");
                first = false;
            }
            return rows.Append(']').ToString();
        }
        foreach (ulong id in HostIds(parameters).Where(exists).Reverse())
        {
            rows.Append(first ? "" : ",").Append(CultureInfo.InvariantCulture, $$"""{"hostid":"{{id}}","host":"h{{count - (long)id:D6}}","name":"h{{count - (long)id:D6}}"}""");
            first = false;
        }
        return rows.Append(']').ToString();
    }

    [Fact]
    public async Task Twelve_thousand_hosts_are_one_ids_call_and_three_pages_in_the_ids_order()
    {
        using Api api = Build(script => script.On("host.get", parameters => Hosts(parameters, 12_000)));

        List<ulong> ids = [];
        await foreach (ZabbixHost host in api.Zabbix.Hosts.EnumerateAsync(q => { q.Output = ZabbixOutput.Extend; q.SelectTags = ZabbixOutput.Extend; q.MonitoredHosts = true; }, Cancel))
            ids.Add(host.HostId!.Value);

        Assert.Equal(Enumerable.Range(1, 12_000).Select(id => (ulong)id), ids);
        JsonElement[] calls = [.. api.Script.ParamsOf("host.get")];
        Assert.Equal(4, calls.Length);
        // the ids' call: the id alone, sorted by it, no select, the caller's filter kept
        Assert.True(IdsOnly(calls[0]));
        Assert.Equal("""["hostid"]""", calls[0].GetProperty("sortfield").GetRawText());
        Assert.False(calls[0].TryGetProperty("selectTags", out _));
        Assert.True(calls[0].TryGetProperty("monitored_hosts", out _));
        // each page: 5,000 ids at most, the caller's output and select, no sort, no limit
        Assert.Equal([5000, 5000, 2000], calls[1..].Select(call => HostIds(call).Count));
        Assert.All(calls[1..], call =>
        {
            Assert.Equal("\"extend\"", call.GetProperty("output").GetRawText());
            Assert.True(call.TryGetProperty("selectTags", out _));
            Assert.True(call.TryGetProperty("monitored_hosts", out _));
            Assert.False(call.TryGetProperty("sortfield", out _));
            Assert.False(call.TryGetProperty("limit", out _));
        });
    }

    [Fact]
    public async Task The_callers_sort_and_limit_decide_the_ids_and_their_order()
    {
        using Api api = Build(script => script.On("host.get", parameters => Hosts(parameters, 9_000)));

        List<ulong> ids = [];
        await foreach (ZabbixHost host in api.Zabbix.Hosts.EnumerateAsync(q => { q.Sort = [ZabbixHostFields.VisibleName]; q.Limit = 7_000; }, Cancel))
            ids.Add(host.HostId!.Value);

        Assert.Equal(Enumerable.Range(2_001, 7_000).Reverse().Select(id => (ulong)id), ids);
        JsonElement[] calls = [.. api.Script.ParamsOf("host.get")];
        Assert.Equal(7_000, calls[0].GetProperty("limit").GetInt64());
        Assert.Contains("\"name\"", calls[0].GetProperty("sortfield").GetRawText(), StringComparison.Ordinal);
        // a page names the id in its output, so it can be put back in order, beside the fields the caller asked for
        Assert.Equal(3, calls.Length);
    }

    [Fact]
    public async Task A_host_deleted_between_the_two_calls_is_skipped()
    {
        using Api api = Build(script => script.On("host.get", parameters => Hosts(parameters, 6_000, exists: id => id % 1000 != 0)));

        int count = 0;
        await foreach (ZabbixHost _ in api.Zabbix.Hosts.EnumerateAsync(_ => { }, Cancel)) count++;

        Assert.Equal(5_994, count);
    }

    [Fact]
    public async Task A_page_is_read_only_when_the_enumeration_reaches_it_and_cancellation_stops_the_next()
    {
        using Api api = Build(script => script.On("host.get", parameters => Hosts(parameters, 12_000)));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        IAsyncEnumerable<ZabbixHost> hosts = api.Zabbix.Hosts.EnumerateAsync(_ => { }, stop.Token);
        Assert.Empty(api.Script.ParamsOf("host.get"));
        int read = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (ZabbixHost _ in hosts)
                if (++read == 5_000) await stop.CancelAsync();
        });

        Assert.Equal(5_000, read);
        Assert.Equal(2, api.Script.ParamsOf("host.get").Count());
    }

    [Fact]
    public void Arguments_are_checked_when_the_call_is_made()
    {
        using Api api = Build(script => script);

        Assert.Throws<ArgumentNullException>(() => api.Zabbix.Hosts.EnumerateAsync((ZabbixHostGetParameters)null!, Cancel));
        Assert.Throws<ArgumentNullException>(() => api.Zabbix.Hosts.EnumerateAsync((Action<ZabbixHostGetParameters>)null!, Cancel));
        Assert.Throws<ArgumentOutOfRangeException>(() => api.Zabbix.Items.EnumerateAsync(q => q.Limit = 0, Cancel));
        var query = new ZabbixHostGetParameters { Sort = [ZabbixHostFields.VisibleName], Limit = 3 };
        _ = api.Zabbix.Hosts.EnumerateAsync(query, Cancel);
        Assert.NotNull(query.Sort);
        Assert.Equal(3, query.Limit);
    }

    [Fact]
    public void The_ids_reply_reads_strings_and_numbers_skips_other_fields_and_refuses_an_object_without_its_id()
    {
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<IReadOnlyList<ulong>> ids = ZabbixIdRead.Ids("itemid");

        Assert.Equal([1UL, 18446744073709551615UL, 3UL, 4UL], JsonSerializer.Deserialize("""[{"itemid":"1"},{"x":{"y":[1]},"itemid":"18446744073709551615"},{"itemid":3},{"itemid":"\u0034"}]""", ids));
        Assert.Empty(JsonSerializer.Deserialize("[]", ids)!);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""[{"hostid":"1"}]""", ids));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""[{"itemid":"abc"}]""", ids));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""[{"itemid":-1}]""", ids));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""{"itemid":"1"}""", ids));
    }
}
