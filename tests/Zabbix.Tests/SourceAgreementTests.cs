// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// Where the SDK has to read the API as the frontend's PHP does, not as its manual says: a get option the code tests only
/// for null, a last value older than the history period, an event of another source than a trigger's, the fields the code
/// requires, and the requests the versions would answer differently.
/// </summary>
public sealed class SourceAgreementTests
{
    [Fact]
    public async Task An_ignored_predicate_never_reaches_a_read_count_or_query_action()
    {
        using Api api = Build(s => s);
        ZabbixClient client = api.Client;
        CancellationToken token = TestContext.Current.CancellationToken;
        const string marker = "excluded-value";
        await Assert.ThrowsAsync<ArgumentException>(() => client.Items.ListAsync(q => q.Filter.LastValue = [marker], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Items.ListAsync(q => q.Filter.LastClock = [DateTimeOffset.UnixEpoch], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Items.CountAsync(q => q.Search["prevvalue"] = marker, token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Items.Where(i => i.LastValue == marker).Take(1).ToListAsync(token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Items.Where(i => i.LastValue == marker).CountAsync(token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Items.Where(i => i.LastValue == marker).DeleteAsync(token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Items.ListAsync(q => q.Filter.Error = [marker], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DiscoveryRules.ListAsync(q => q.Filter.Error = [marker], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Images.ListAsync(q => q.Search.ImageData = marker, token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Scripts.ListAsync(q => q.Filter.Command = [marker], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Templates.ListAsync(q => q.Filter.LinkType = [ZabbixTemplateLinkType.Manual], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Users.ListAsync(q => q.Filter.Provisioned = [true], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Users.CountAsync(q => q.Filter.Provisioned = [false], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.UserMacros.CountAsync(q => q.Filter.GlobalMacroId = [new(1)], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.UserMacros.ListAsync(q => q.GlobalMacroIds = [new(1)], token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.UserMacros.ListAsync(q => { q.GlobalMacro = true; q.HostIds = [new(1)]; }, token));
        var source = await Assert.ThrowsAsync<ArgumentException>(() => client.History.ListAsync(q => q.Filter.Source = [marker], token));
        Assert.Contains("Select log history", source.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(marker, source.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArgumentException>(() => client.History.CountAsync(q => q.Search.Value = marker, token));
        Assert.Empty(api.Script.Calls);
    }

    [Theory]
    [InlineData(7, 0)]
    [InlineData(7, 4)]
    public async Task Nested_fields_use_the_connected_servers_version(int major, int minor)
    {
        Version version = new(major, minor);
        var fake = new FakeZabbixApi(version);
        await using var client = ZabbixClient.CreateBuilder().UseFakeApi(fake).WithToken("tok").Build();
        CancellationToken token = TestContext.Current.CancellationToken;
        ZabbixVersionException error = await Assert.ThrowsAsync<ZabbixVersionException>(() =>
            client.Proxies.ListAsync(q => q.Search.TlsIssuer = "not-in-error", token));
        Assert.Equal("search.tls_issuer", error.Field);
        Assert.Equal(new Version(8, 0), error.Since);
        Assert.DoesNotContain("not-in-error", error.Message, StringComparison.Ordinal);
        Assert.False(ZabbixApiMethods.SupportsField(ZabbixApiMethod.ProxyGet, "search.tls_issuer", version));
        Assert.True(ZabbixApiMethods.SupportsField(ZabbixApiMethod.ProxyGet, "filter.tls_issuer", version));
        await Assert.ThrowsAsync<ZabbixVersionException>(() => client.Users.CountAsync(q => q.Search.DefaultMaintenancePeriod = "1h", token));
        await Assert.ThrowsAsync<ZabbixVersionException>(() => client.UserGroups.ListAsync(q => q.Filter.ProxyMode = [ZabbixProxyMode.Allow], token));
        await Assert.ThrowsAsync<ZabbixVersionException>(() => client.Items.ListAsync(q => q.Filter["time_shift"] = "1h", token));
        Assert.DoesNotContain(fake.Calls, c => c.Method != ZabbixApiMethod.ApiInfoGetVersion);
    }

    [Fact]
    public async Task Event_sorting_depends_on_whether_the_request_groups_objects()
    {
        using Api api = Build(s => s.On("event.get", """[{"objectid":"11","rowscount":"3"}]"""));
        var byCount = new Requests.ZabbixEventGetParameters { Sort = [new ZabbixField<ZabbixEvent>("rowscount").Descending()] };
        var byClock = new Requests.ZabbixEventGetParameters { Sort = [ZabbixEventFields.Clock] };
        CancellationToken token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentException>(() => api.Client.Events.ListAsync(byCount, token));
        await Assert.ThrowsAsync<ArgumentException>(() => api.Client.Events.CountAsync(byCount, token));
        await Assert.ThrowsAsync<ArgumentException>(() => api.Client.Events.CountByObjectAsync(byClock, token));
        Assert.Empty(api.Script.Calls);
        Assert.Equal(3, (await api.Client.Events.CountByObjectAsync(byCount, token))[11]);
        Assert.Single(api.Script.ParamsOf("event.get"));
    }

    [Fact]
    public async Task Explicit_query_modes_and_ordinary_filters_still_work()
    {
        using Api api = Build(s => s.On("history.get", "[]").On("usermacro.get", "[]").On("item.get", "[]"));
        CancellationToken token = TestContext.Current.CancellationToken;
        await api.Client.History.ListAsync(q => { q.ValueType = ZabbixItemValueType.Log; q.Search.Source = "x"; }, token);
        await api.Client.UserMacros.ListAsync(q => { q.GlobalMacro = true; q.Filter.GlobalMacroId = [new(1)]; }, token);
        await api.Client.Items.ListAsync(q => q.Search.Error = "x", token);
        Assert.Single(api.Script.ParamsOf("history.get"));
        Assert.Single(api.Script.ParamsOf("usermacro.get"));
        Assert.Single(api.Script.ParamsOf("item.get"));
        Assert.DoesNotContain("rowscount", ZabbixEventGetParameters.SortableFields.AsEnumerable());
        Assert.Empty(ZabbixTaskGetParameters.SortableFields);
    }

    private sealed record Api(ZabbixClient Client, FakeZabbixApi Script, ServiceProvider Provider) : IDisposable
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

    [Fact]
    public async Task A_get_option_the_server_reads_as_present_or_not_is_left_out_when_false_and_sent_when_true()
    {
        using Api api = Build(s => s.On("host.get", "[]").On("trigger.get", "[]"));
        CancellationToken token = TestContext.Current.CancellationToken;

        await api.Client.Hosts.ListAsync(q => { q.MonitoredHosts = false; q.WithItems = false; }, token);
        await api.Client.Hosts.ListAsync(q => q.MonitoredHosts = true, token);
        await api.Client.Triggers.ListAsync(q => q.ExpandDescription = false, token);

        JsonElement[] hosts = [.. api.Script.ParamsOf("host.get")];
        Assert.False(hosts[0].TryGetProperty("monitored_hosts", out _));
        Assert.False(hosts[0].TryGetProperty("with_items", out _));
        Assert.True(hosts[1].GetProperty("monitored_hosts").GetBoolean());
        Assert.False(api.Script.ParamsOf("trigger.get").Single().TryGetProperty("expandDescription", out _));
    }

    [Fact]
    public async Task A_get_option_the_server_reads_by_its_value_still_sends_false()
    {
        using Api api = Build(s => s.On("item.get", "[]").On("event.get", "[]"));
        CancellationToken token = TestContext.Current.CancellationToken;

        await api.Client.Items.ListAsync(q => q.Monitored = false, token);
        await api.Client.Events.ListAsync(q => q.Acknowledged = false, token);

        Assert.False(api.Script.ParamsOf("item.get").Single().GetProperty("monitored").GetBoolean());
        Assert.False(api.Script.ParamsOf("event.get").Single().GetProperty("acknowledged").GetBoolean());
    }

    [Fact]
    public void A_presence_option_keeps_false_on_the_record_and_compares_by_it()
    {
        var unset = new ZabbixHostGetParameters();
        var off = new ZabbixHostGetParameters { MonitoredHosts = false };

        Assert.False(off.MonitoredHosts);
        Assert.NotEqual(unset, off);
    }

    private const string OldItem = """[{"itemid":"7","hostid":"11","key_":"daily.check","value_type":"3","lastvalue":"0","lastclock":"0","lastns":"0","hosts":[{"hostid":"11","host":"db-01"}]}]""";

    [Fact]
    public async Task A_last_value_older_than_the_history_period_is_read_from_history()
    {
        using Api api = Build(s => s.On("item.get", OldItem).On("history.get", """[{"itemid":"7","clock":"1699000000","ns":"5","value":"42"}]"""));
        ZabbixHostItemResource item = api.Client.Hosts.ByName("db-01").Items.ByKey("daily.check");

        ZabbixValue? found = await item.FindLastAsync(TestContext.Current.CancellationToken);
        ZabbixValue got = await item.GetLastAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(found);
        Assert.Equal("42", found.Value);
        Assert.Equal(1_699_000_000, found.Instant.Seconds);
        Assert.Equal(found, got);
        JsonElement history = api.Script.ParamsOf("history.get").First();
        Assert.Equal(1, history.GetProperty("limit").GetInt32());
        Assert.Equal(3, history.GetProperty("history").GetInt32());
        Assert.Equal("7", history.GetProperty("itemids")[0].GetString());
        Assert.Equal("clock", history.GetProperty("sortfield")[0].GetString());
        Assert.Equal("DESC", history.GetProperty("sortorder")[0].GetString());
    }

    [Fact]
    public async Task A_last_value_inside_the_history_period_costs_no_history_read()
    {
        const string recent = """[{"itemid":"7","hostid":"11","key_":"daily.check","value_type":"3","lastvalue":"9","lastclock":"1700000000","lastns":"0","hosts":[{"hostid":"11","host":"db-01"}]}]""";
        using Api api = Build(s => s.On("item.get", recent));

        ZabbixValue? found = await api.Client.Hosts.ByName("db-01").Items.ByKey("daily.check").FindLastAsync(TestContext.Current.CancellationToken);

        Assert.Equal("9", found?.Value);
        Assert.Empty(api.Script.ParamsOf("history.get"));
    }

    [Fact]
    public async Task An_item_whose_history_is_empty_is_found_null_and_got_as_not_found()
    {
        using Api api = Build(s => s.On("item.get", OldItem).On("history.get", "[]"));
        ZabbixHostItemResource item = api.Client.Hosts.ByName("db-01").Items.ByKey("daily.check");

        Assert.Null(await item.FindLastAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ZabbixNotFoundException>(() => item.GetLastAsync(TestContext.Current.CancellationToken));
    }

    // An event.get that has the event only under one source and object, as the server's WHERE on both does.
    private static Func<JsonElement, string> EventOnlyAs(int source, int kind) => parameters =>
        parameters.TryGetProperty("source", out JsonElement s) && s.GetInt32() == source && parameters.TryGetProperty("object", out JsonElement o) && o.GetInt32() == kind
            ? string.Create(CultureInfo.InvariantCulture, $$"""[{"eventid":"500","source":"{{source}}","object":"{{kind}}","objectid":"7","name":"Item became unsupported"}]""")
            : "[]";

    [Fact]
    public async Task An_event_of_another_source_is_found_by_its_id_asking_source_by_source_and_stopping_at_it()
    {
        using Api api = Build(s => s.On("event.get", EventOnlyAs(source: 3, kind: 4)));

        ZabbixEvent? found = await api.Client.Events.FindAsync(500, TestContext.Current.CancellationToken);

        Assert.Equal(500UL, found?.EventId);
        JsonElement[] calls = [.. api.Script.ParamsOf("event.get")];
        Assert.Equal(2, calls.Length);                                                       // trigger events first, then the internal item events
        Assert.All(calls, call => Assert.Equal("500", call.GetProperty("eventids")[0].GetString()));
        Assert.Equal((0, 0), (calls[0].GetProperty("source").GetInt32(), calls[0].GetProperty("object").GetInt32()));
        Assert.Equal((3, 4), (calls[1].GetProperty("source").GetInt32(), calls[1].GetProperty("object").GetInt32()));
    }

    [Fact]
    public async Task An_event_id_no_event_has_costs_one_call_per_source_and_object_and_is_null()
    {
        using Api api = Build(s => s.On("event.get", "[]"));

        Assert.Null(await api.Client.Events.FindAsync(500, TestContext.Current.CancellationToken));
        Assert.False(await api.Client.Events.ById(500).ExistsAsync(TestContext.Current.CancellationToken));

        (int, int)[] asked = [.. api.Script.ParamsOf("event.get").Select(call => (call.GetProperty("source").GetInt32(), call.GetProperty("object").GetInt32()))];
        Assert.Equal(16, asked.Length);
        Assert.Equal([(0, 0), (3, 4), (3, 0), (3, 5), (4, 6), (1, 1), (1, 2), (2, 3)], asked[..8]);
    }

    [Fact]
    public async Task An_event_whose_source_and_object_are_known_is_found_in_one_call()
    {
        using Api api = Build(s => s.On("event.get", EventOnlyAs(source: 1, kind: 2)));

        ZabbixEvent? found = await api.Client.Events.FindAsync(500, ZabbixEventSource.Discovery, ZabbixEventObject.DiscoveredService, TestContext.Current.CancellationToken);

        Assert.Equal(500UL, found?.EventId);
        Assert.Single(api.Script.ParamsOf("event.get"));
    }

    [Theory]
    [InlineData(typeof(ZabbixTagFilter), nameof(ZabbixTagFilter.Tag))]
    [InlineData(typeof(ZabbixNetworkDiscoveryCheckRequest), nameof(ZabbixNetworkDiscoveryCheckRequest.Type))]
    [InlineData(typeof(ZabbixHostInterfaceReplaceHostInterfacesInterfaceRequest), nameof(ZabbixHostInterfaceReplaceHostInterfacesInterfaceRequest.Type))]
    [InlineData(typeof(ZabbixNetworkDiscoveryRuleCreateRequest), nameof(ZabbixNetworkDiscoveryRuleCreateRequest.Checks))]
    public void A_field_the_server_requires_is_required_by_the_type(Type record, string member)
        => Assert.NotNull(record.GetProperty(member)!.GetCustomAttribute<RequiredMemberAttribute>());

    /// <summary>
    /// <c>drule.create</c> refuses a rule without checks ("Cannot save discovery rule without checks.", <c>CDRule.php</c>
    /// 8.0:263-268), so the constructor that takes the required fields takes them; an update may leave them as they are.
    /// </summary>
    [Fact]
    public void A_network_discovery_rule_is_created_with_its_checks_and_updated_without()
    {
        Type[] create = [.. typeof(ZabbixNetworkDiscoveryRuleCreateRequest).GetConstructors()
            .Select(constructor => constructor.GetParameters()).Single(parameters => parameters.Length > 0).Select(parameter => parameter.ParameterType)];

        Assert.Equal([typeof(string), typeof(string), typeof(IReadOnlyList<ZabbixNetworkDiscoveryCheckRequest>)], create);
        Assert.Null(typeof(ZabbixNetworkDiscoveryRuleUpdateRequest).GetProperty(nameof(ZabbixNetworkDiscoveryRuleUpdateRequest.Checks))!.GetCustomAttribute<RequiredMemberAttribute>());
    }

    [Fact]
    public async Task A_tag_filter_sends_its_tag()
    {
        using Api api = Build(s => s.On("problem.get", "[]"));

        await api.Client.Problems.ListAsync(q => q.Tags = [new ZabbixTagFilter("service") { Value = "web" }], TestContext.Current.CancellationToken);

        JsonElement tag = api.Script.ParamsOf("problem.get").Single().GetProperty("tags")[0];
        Assert.Equal(("service", "web"), (tag.GetProperty("tag").GetString(), tag.GetProperty("value").GetString()));
    }

    [Fact]
    public void A_map_s_links_are_taken_on_every_version_and_only_their_newer_fields_on_newer_ones()
    {
        Assert.Null(typeof(ZabbixMapCreateRequest).GetProperty(nameof(ZabbixMapCreateRequest.Links))!.GetCustomAttribute<ZabbixSupportedAttribute>());
        Assert.Null(typeof(ZabbixMapLinkRequest).GetProperty(nameof(ZabbixMapLinkRequest.LinkTriggers))!.GetCustomAttribute<ZabbixSupportedAttribute>());
        Assert.NotNull(typeof(ZabbixMapLinkRequest).GetProperty(nameof(ZabbixMapLinkRequest.IndicatorType))!.GetCustomAttribute<ZabbixSupportedAttribute>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_limit_below_one_is_refused_before_it_is_sent(int limit)
    {
        using Api api = Build(s => s.On("host.get", "[]"));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.Client.Hosts.ListAsync(q => q.Limit = limit, TestContext.Current.CancellationToken));

        Assert.Empty(api.Script.Calls);
    }

    [Fact]
    public async Task An_empty_list_in_a_filter_is_refused_before_it_is_sent_by_the_typed_member_and_the_indexer()
    {
        using Api api = Build(s => s.On("host.get", "[]"));
        CancellationToken token = TestContext.Current.CancellationToken;

        ArgumentException typed = await Assert.ThrowsAsync<ArgumentException>(() => api.Client.Hosts.ListAsync(q => q.Filter.HostName = [], token));
        await Assert.ThrowsAsync<ArgumentException>(() => api.Client.Hosts.ListAsync(q => q.Filter["host"] = Array.Empty<string>(), token));
        await Assert.ThrowsAsync<ArgumentException>(() => api.Client.Hosts.CountAsync(q => q.Filter.HostName = [], token));
        await api.Client.Hosts.ListAsync(q => q.Filter.HostName = ["web-01"], token);

        Assert.Contains("The filter's field 'host' is an empty list", typed.Message, StringComparison.Ordinal);
        Assert.Single(api.Script.Calls);
    }

    [Fact]
    public void The_item_types_are_the_ones_a_server_takes_or_returns()
    {
        long[] values = [.. Enum.GetValues<ZabbixItemType>().Select(type => (long)type)];

        Assert.DoesNotContain(1L, values);                                                   // ITEM_TYPE_SNMPV1
        Assert.DoesNotContain(4L, values);                                                   // ITEM_TYPE_SNMPV2C
        Assert.DoesNotContain(6L, values);                                                   // ITEM_TYPE_SNMPV3
        Assert.DoesNotContain(8L, values);                                                   // ITEM_TYPE_AGGREGATE
        Assert.Contains(20L, values);                                                        // ITEM_TYPE_SNMP
    }

    /// <summary>
    /// An enum has the values a server takes or returns for its fields, and no define that merely shares the prefix: a
    /// frontend filter's "any", an internal marker, a status no item has had since 2.2, an event processing rule's
    /// condition types on an action (<c>schema/overlay.json</c> records the source for each exclusion).
    /// </summary>
    [Theory]
    [InlineData(typeof(ZabbixCepRuleOperationConditionType), new long[] { 0, 25, 26, 30, 31, 32, 33, 34, 35 })]   // 0 is the generator's None
    [InlineData(typeof(ZabbixInterfaceType), new long[] { 0, 1, 2, 3, 4 })]                                  // 0 is the generator's None
    [InlineData(typeof(ZabbixTimePeriodType), new long[] { 0, 2, 3, 4 })]
    [InlineData(typeof(ZabbixMonitoredBy), new long[] { 0, 1, 2 })]
    [InlineData(typeof(ZabbixReportStatus), new long[] { 0, 1 })]
    [InlineData(typeof(ZabbixItemStatus), new long[] { 0, 1 })]
    [InlineData(typeof(ZabbixVaultProvider), new long[] { 0, 1 })]
    public void An_enum_has_only_the_values_a_server_takes_or_returns(Type type, long[] expected)
        => Assert.Equal(expected, ValuesOf(type));

    [Fact]
    public void An_action_condition_is_none_of_an_event_processing_rule_s()
        => Assert.DoesNotContain(ValuesOf(typeof(ZabbixActionConditionType)), value => value >= 30);

    /// <summary>
    /// Members only a read returns stay: a web scenario step's posts as form fields (<c>ZBX_POSTTYPE_FORM</c>,
    /// <c>CHttpTestManager.php</c> 8.0:866) and the permission of a map element the user cannot read (<c>PERM_NONE</c>,
    /// <c>CMap.php</c> 8.0:3626).
    /// </summary>
    [Fact]
    public void A_value_only_a_read_returns_stays_a_member()
    {
        Assert.Contains(1L, ValuesOf(typeof(ZabbixItemPostType)));
        Assert.Contains(-1L, ValuesOf(typeof(ZabbixPermissionLevel)));
    }

    private static long[] ValuesOf(Type type)
        => [.. Enum.GetValues(type).Cast<object>().Select(value => Convert.ToInt64(value, CultureInfo.InvariantCulture)).Distinct().Order()];

    /// <summary>
    /// Zabbix 8.0's fifth media type (<c>MEDIA_TYPE_PUSH</c>, <c>defines.inc.php</c> 8.0:984): <c>mediatype.create</c>
    /// takes it through <c>CMediatypeHelper::getSupportedMediaTypes()</c>, a set the extractor once dropped unevaluated.
    /// </summary>
    [Fact]
    public void A_push_media_type_is_a_member_from_8_0_on()
    {
        FieldInfo? push = typeof(ZabbixMediaTypeKind).GetField("Push");

        Assert.NotNull(push);
        Assert.Equal(5, Convert.ToInt32(push.GetValue(null), CultureInfo.InvariantCulture));
        Assert.Equal("8.0", push.GetCustomAttribute<ZabbixSupportedAttribute>()!.Version);
    }
}
