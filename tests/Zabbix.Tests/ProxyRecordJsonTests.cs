// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Hosting;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.Tests;

/// <summary>
/// The proxy protocol's records carry typed values and read and write the frames a 7.0, 7.4 and 8.0 server exchanges: a
/// time as Unix seconds, a length of time as whole seconds or as Zabbix's text, an address as its text, a TLS mode and an
/// availability as the numbers the server keeps, and the backlog as <c>more</c>, left out when nothing waits. Each frame is
/// written here from the protocol's tags, field by field.
/// </summary>
public sealed class ProxyRecordJsonTests
{
    private static readonly DateTimeOffset Clock = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    [Theory]
    [InlineData("7.0.31", 0)]
    [InlineData("7.4.15", 4)]
    [InlineData("8.0.0rc1", 0)]
    public void A_server_s_answer_to_proxy_data_reads_its_tasks_as_typed_records(string version, int minor)
    {
        string frame = $$"""
            {"response":"success","upload":"enabled","version":"{{version}}","tasks":[
             {"type":2,"clock":1700000000,"ttl":3600,"command_type":2,"command":"uptime","execute_on":0,"port":22,"authtype":1,
              "username":"zabbix","password":"","publickey":"id_ed25519.pub","privatekey":"id_ed25519","alertid":0,"parent_taskid":41,"hostid":10084},
             {"type":6,"clock":1700000001,"ttl":0,"itemid":42001}]}
            """;

        ZabbixProxyResponse response = JsonSerializer.Deserialize(frame, ZabbixProxyJson.Default.ZabbixProxyResponse)!;

        Assert.Equal(("success", false, minor), (response.Response, response.UploadDisabled, response.Version?.Minor));
        Assert.Collection(response.Tasks!,
            command =>
            {
                Assert.Equal((ZabbixProxyTaskType.RemoteCommand, Clock, TimeSpan.FromHours(1)), (command.Type, command.Clock, command.Ttl));
                Assert.Equal((ZabbixScriptType.Ssh, "uptime", ZabbixScriptExecuteOn.Agent, 22), (command.CommandType, command.Command, command.ExecuteOn, command.Port));
                Assert.Equal((ZabbixItemAuthenticationType.PublicKey, "zabbix", "id_ed25519.pub", "id_ed25519"), (command.AuthType, command.UserName, command.PublicKey, command.PrivateKey));
                Assert.Equal((41UL, 10084UL, 0UL), (command.ParentTaskId, command.HostId, command.AlertId));
                Assert.Null(command.ItemId);
            },
            checkNow =>
            {
                Assert.Equal((ZabbixProxyTaskType.CheckNow, Clock.AddSeconds(1), TimeSpan.Zero, 42001UL), (checkNow.Type, checkNow.Clock, checkNow.Ttl, checkNow.ItemId));
                Assert.Null(checkNow.CommandType);
            });
    }

    [Fact]
    public void A_proxy_data_request_writes_its_typed_values_as_the_server_reads_them()
    {
        var request = new ZabbixProxyDataRequest("proxy data", "proxy-01", "session-1",
            history: [new ZabbixProxyHistoryItem(40, 100, Clock, "no such file", ZabbixItemState.NotSupported)],
            discovery: [new ZabbixProxyDiscoveryItem(Clock, 5, 6, IPAddress.Parse("10.0.0.1"), "", 22, "ssh", 0)],
            autoregistration: [new ZabbixProxyAutoregistrationItem(Clock, "new-host", IPAddress.Parse("10.0.0.2"), "", 10050, "linux", ZabbixProxyAutoregistrationConnection.IP, tlsAccepted: ZabbixTlsConnectMode.Psk)],
            availability: [new ZabbixProxyAvailabilityItem(7, ZabbixAvailability.False, "Get value from agent failed")],
            tasks: [new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, Clock, TimeSpan.Zero, ZabbixProxyTaskResultStatus.Completed, info: "up 3 days", parentTaskId: 41)],
            more: ZabbixProxyBacklog.More, version: new Version(7, 4, 15), clock: Clock.AddTicks(5_000), proxyDelay: TimeSpan.FromSeconds(12));

        JsonElement json = JsonSerializer.SerializeToElement(request, ZabbixProxyJson.Default.ZabbixProxyDataRequest);
        JsonElement registered = json.GetProperty("auto registration")[0];
        JsonElement interfaceRow = json.GetProperty("interface availability")[0];
        JsonElement result = json.GetProperty("tasks")[0];

        Assert.Equal((1, 12L, "7.4.15"), (json.GetProperty("more").GetInt32(), json.GetProperty("proxy_delay").GetInt64(), json.GetProperty("version").GetString()));
        Assert.Equal((1_700_000_000L, 500_000L), (json.GetProperty("clock").GetInt64(), json.GetProperty("ns").GetInt64()));
        Assert.Equal(("10.0.0.2", 2, 1_700_000_000L), (registered.GetProperty("ip").GetString(), registered.GetProperty("tls_accepted").GetInt32(), registered.GetProperty("clock").GetInt64()));
        Assert.Equal((10050, 1, "linux"), (registered.GetProperty("port").GetInt32(), registered.GetProperty("flags").GetInt32(), registered.GetProperty("host_metadata").GetString()));
        Assert.Equal((7L, 2, "Get value from agent failed"), (interfaceRow.GetProperty("interfaceid").GetInt64(), interfaceRow.GetProperty("available").GetInt32(), interfaceRow.GetProperty("error").GetString()));
        Assert.Equal((3, 0L, 41L, "up 3 days"), (result.GetProperty("type").GetInt32(), result.GetProperty("ttl").GetInt64(), result.GetProperty("parent_taskid").GetInt64(), result.GetProperty("info").GetString()));
        Assert.Equal(0, result.GetProperty("status").GetInt32());
        Assert.Equal((1, "no such file"), (json.GetProperty("history data")[0].GetProperty("state").GetInt32(), json.GetProperty("history data")[0].GetProperty("value").GetString()));
        Assert.Equal("10.0.0.1", json.GetProperty("discovery data")[0].GetProperty("ip").GetString());
    }

    [Fact]
    public void A_request_with_nothing_behind_it_leaves_more_and_proxy_delay_out()
    {
        var request = new ZabbixProxyDataRequest("proxy data", "proxy-01", "session-1", history: null, discovery: null, autoregistration: null,
            availability: null, tasks: null, more: ZabbixProxyBacklog.None, version: new Version(8, 0, 0), clock: Clock, proxyDelay: null);

        JsonElement json = JsonSerializer.SerializeToElement(request, ZabbixProxyJson.Default.ZabbixProxyDataRequest);

        Assert.False(json.TryGetProperty("more", out _));
        Assert.False(json.TryGetProperty("proxy_delay", out _));
    }

    [Fact]
    public void An_auto_registration_s_address_reads_and_writes_as_its_text()
    {
        ZabbixProxyAutoregistrationItem six = JsonSerializer.Deserialize("""{"clock":1700000000,"host":"web-06","ip":"::1","port":10050}""", ZabbixProxyJson.Default.ZabbixProxyAutoregistrationItem)!;
        ZabbixProxyAutoregistrationItem named = JsonSerializer.Deserialize("""{"clock":1700000000,"host":"web-07","ip":"","dns":"web-07.example","flags":2}""", ZabbixProxyJson.Default.ZabbixProxyAutoregistrationItem)!;

        Assert.Equal(IPAddress.IPv6Loopback, six.IP);
        Assert.Contains("\"ip\":\"::1\"", JsonSerializer.Serialize(six, ZabbixProxyJson.Default.ZabbixProxyAutoregistrationItem), StringComparison.Ordinal);
        Assert.Equal((null, "web-07.example", ZabbixProxyAutoregistrationConnection.Dns), (named.IP, named.Dns, named.Connection));   // empty text is no address: a DNS-only agent
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""{"clock":1700000000,"host":"web-08","ip":"web-08"}""", ZabbixProxyJson.Default.ZabbixProxyAutoregistrationItem));
    }

    [Fact]
    public void An_active_checks_answer_reads_each_item_s_key_modified_time_and_timeout_as_typed_values()
    {
        const string Frame = """
            {"response":"success","config_revision":3,"data":[
             {"key":"system.cpu.load[all,avg1]","itemid":42001,"delay":"30s","lastlogsize":0,"mtime":0,"timeout":"3s"},
             {"key":"log[/var/log/syslog]","itemid":42002,"delay":"1m","lastlogsize":4096,"mtime":1700000000,"timeout":"{$AGENT.TIMEOUT}"},
             {"key":"app.queue[orders","itemid":42003,"delay":"30s","lastlogsize":0,"mtime":0}]}
            """;

        ZabbixActiveChecksResponse response = JsonSerializer.Deserialize(Frame, ZabbixActiveAgentJson.Default.ZabbixActiveChecksResponse)!;
        ZabbixItemAssignment load = response.Data![0], log = response.Data[1], unread = response.Data[2];

        Assert.Equal(("system.cpu.load[all,avg1]", DateTimeOffset.UnixEpoch, TimeSpan.FromSeconds(3)), (load.Key.ToString(), load.ModifiedTime, load.Timeout?.Length));
        Assert.Equal((4096L, Clock, "{$AGENT.TIMEOUT}"), (log.LastLogSize, log.ModifiedTime, log.Timeout?.ToString()));
        Assert.Null(log.Timeout?.Length);                                                    // a macro the server left is no length
        Assert.Equal("app.queue[orders", unread.Key.ToString());                            // kept as written: that item's "not supported"
        Assert.Null(unread.Timeout);
        string written = Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(response, ZabbixActiveAgentJson.Default.ZabbixActiveChecksResponse));
        Assert.Contains("\"key\":\"log[/var/log/syslog]\"", written, StringComparison.Ordinal);
        Assert.Contains("\"mtime\":1700000000", written, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"request":"zabbix.stats","type":"queue","params":{"from":"10m","to":"1h"}}""", ZabbixProxyStatisticsType.Queue, "10m", "1h")]
    [InlineData("""{"request":"zabbix.stats"}""", ZabbixProxyStatisticsType.Internal, null, null)]
    [InlineData("""{"request":"zabbix.stats","type":"queue","params":{"from":"{$QUEUE.FROM}"}}""", ZabbixProxyStatisticsType.Queue, "{$QUEUE.FROM}", null)]
    [InlineData("""{"request":"zabbix.stats","type":"processes"}""", ZabbixProxyStatisticsType.Internal, null, null)]
    [InlineData("""{"request":"zabbix.stats","type":5,"params":{"from":600,"to":{"m":1}}}""", ZabbixProxyStatisticsType.Internal, null, null)]
    [InlineData("""{"request":"zabbix.stats","type":"queue","params":{"from":"10m",""", ZabbixProxyStatisticsType.Queue, "10m", null)]
    [InlineData("""["zabbix.stats"]""", ZabbixProxyStatisticsType.Internal, null, null)]
    [InlineData("""{"request":"zabbix.stats","type":"queue","params":{"from":"10m","to":"\ud800"}}""", ZabbixProxyStatisticsType.Queue, "10m", null)]
    public void A_statistics_request_reads_its_type_and_its_queue_window_as_the_server_wrote_them(string frame, ZabbixProxyStatisticsType type, string? from, string? to)
    {
        var peer = new IPEndPoint(IPAddress.Loopback, 40_000);

        ZabbixProxyStatisticsRequest request = ZabbixProxyStatisticsRequest.Read(Encoding.UTF8.GetBytes(frame), peer);

        Assert.Equal((type, from, to), (request.Type, request.From?.ToString(), request.To?.ToString()));
        Assert.Same(peer, request.Peer);
    }

    [Fact]
    public void The_records_fixed_vocabularies_read_and_write_as_the_numbers_the_server_keeps()
    {
        const string History = """{"id":41,"itemid":100,"clock":1700000000,"ns":0,"value":"no such file","state":1}""";
        const string Result = """{"type":3,"clock":1700000000,"ttl":0,"status":1,"info":"exit 1","parent_taskid":41}""";
        const string Registered = """{"clock":1700000000,"host":"web-07","ip":"10.0.0.7","flags":1}""";
        const string Discovered = """{"clock":1700000000,"drule":5,"dcheck":6,"ip":"10.0.0.1","dns":"","port":22,"value":"ssh","status":0}""";

        ZabbixProxyHistoryItem history = JsonSerializer.Deserialize(History, ZabbixProxyJson.Default.ZabbixProxyHistoryItem)!;
        ZabbixProxyTaskResult result = JsonSerializer.Deserialize(Result, ZabbixProxyJson.Default.ZabbixProxyTaskResult)!;
        ZabbixProxyAutoregistrationItem registered = JsonSerializer.Deserialize(Registered, ZabbixProxyJson.Default.ZabbixProxyAutoregistrationItem)!;
        ZabbixProxyDiscoveryItem discovered = JsonSerializer.Deserialize(Discovered, ZabbixProxyJson.Default.ZabbixProxyDiscoveryItem)!;

        Assert.Equal((ZabbixItemState.NotSupported, ZabbixProxyTaskResultStatus.Failed), (history.State, result.Status));
        Assert.Equal((ZabbixProxyAutoregistrationConnection.IP, IPAddress.Parse("10.0.0.1")), (registered.Connection, discovered.IP));
        Assert.Contains("\"state\":1", JsonSerializer.Serialize(history, ZabbixProxyJson.Default.ZabbixProxyHistoryItem), StringComparison.Ordinal);
        Assert.Contains("\"status\":1", JsonSerializer.Serialize(result, ZabbixProxyJson.Default.ZabbixProxyTaskResult), StringComparison.Ordinal);
        Assert.Contains("\"flags\":1", JsonSerializer.Serialize(registered, ZabbixProxyJson.Default.ZabbixProxyAutoregistrationItem), StringComparison.Ordinal);
        Assert.Contains("\"ip\":\"10.0.0.1\"", JsonSerializer.Serialize(discovered, ZabbixProxyJson.Default.ZabbixProxyDiscoveryItem), StringComparison.Ordinal);
    }

    [Fact]
    public void A_server_s_upload_reads_as_whether_it_has_disabled_uploads_and_is_written_only_when_it_has()
    {
        ZabbixProxyResponse disabled = JsonSerializer.Deserialize("""{"response":"success","upload":"disabled"}""", ZabbixProxyJson.Default.ZabbixProxyResponse)!;
        ZabbixProxyResponse enabled = JsonSerializer.Deserialize("""{"response":"success","upload":"enabled"}""", ZabbixProxyJson.Default.ZabbixProxyResponse)!;
        ZabbixProxyResponse silent = JsonSerializer.Deserialize("""{"response":"success","upload":5}""", ZabbixProxyJson.Default.ZabbixProxyResponse)!;

        Assert.Equal((true, false, false), (disabled.UploadDisabled, enabled.UploadDisabled, silent.UploadDisabled));
        Assert.Contains("\"upload\":\"disabled\"", JsonSerializer.Serialize(disabled, ZabbixProxyJson.Default.ZabbixProxyResponse), StringComparison.Ordinal);
        Assert.DoesNotContain("upload", JsonSerializer.Serialize(enabled, ZabbixProxyJson.Default.ZabbixProxyResponse), StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_with_more_behind_it_says_so_and_one_without_leaves_the_tag_out_whichever_way_it_was_read()
    {
        ZabbixProxyDataRequest more = JsonSerializer.Deserialize("""{"session":"s","version":"7.4.0","more":1}""", ZabbixProxyJson.Default.ZabbixProxyDataRequest)!;
        ZabbixProxyDataRequest done = JsonSerializer.Deserialize("""{"session":"s","version":"7.4.0","more":0}""", ZabbixProxyJson.Default.ZabbixProxyDataRequest)!;

        Assert.Equal((ZabbixProxyBacklog.More, ZabbixProxyBacklog.None), (more.More, done.More));
        Assert.Contains("\"more\":1", JsonSerializer.Serialize(more, ZabbixProxyJson.Default.ZabbixProxyDataRequest), StringComparison.Ordinal);
        Assert.DoesNotContain("more", JsonSerializer.Serialize(done, ZabbixProxyJson.Default.ZabbixProxyDataRequest), StringComparison.Ordinal);
    }
}
