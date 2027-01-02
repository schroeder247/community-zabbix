// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

using System.Buffers.Binary;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using Community.Zabbix;
using Community.Zabbix.Requests;
using Community.Zabbix.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// Every entry point, composed by a host and without one: the API client (generated records and the JSON context), the
// agents, one with a trapper listener, the proxies, a listener of its own, and the wire client, constructed, registered by
// name and built by their builders.
// Nothing listens on port 9, so each call ends in a connection failure, which proves the code ran to the socket under
// Native AOT. A wire call no node received is retried by its Request pipeline, here at once, and each retry is counted.
int registeredRetries = 0;
int apiRetries = 0;
var services = new ServiceCollection();
services.AddZabbixClient("smoke").WithEndpoint("http://127.0.0.1:9/api_jsonrpc.php")
    .ConfigureResilience(resilience =>
    {
        resilience.Retry.Delay = TimeSpan.Zero;
        resilience.Retry.OnRetry = _ =>
        {
            Interlocked.Increment(ref apiRetries);
            return default;
        };
    });
services.AddZabbixPushAgent("relay").WithTrapper(t => t.ListenAnyIP(10099).AllowPeer(IPAddress.Loopback)).AddServerActive("127.0.0.1:9");
services.AddZabbixWireClient("smoke").WithServer("127.0.0.1:9").WithTimeout(TimeSpan.FromSeconds(5))
    .ConfigureResilience(resilience =>
    {
        resilience.Request.Retry.Delay = TimeSpan.Zero;
        resilience.Request.Retry.OnRetry = _ =>
        {
            Interlocked.Increment(ref registeredRetries);
            return default;
        };
    });
await using ServiceProvider provider = services.BuildServiceProvider();
ZabbixClient client = provider.GetRequiredService<IZabbixClientFactory>().CreateClient("smoke");
try
{
    var hosts = await client.Hosts.ListAsync(q =>
    {
        q.Output = [ZabbixHostFields.HostId, ZabbixHostFields.VisibleName];
        q.Sort = [ZabbixHostFields.VisibleName.Descending(), ZabbixHostFields.HostId];
    }).ConfigureAwait(false);
    Console.WriteLine($"hosts: {hosts.Count}");
}
catch (HttpRequestException e)
{
    Console.WriteLine($"api: {e.GetType().Name}");
}

// Exercise the expression tree and its materializer in the native binary, including the selected wire fields.
var projectionApi = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, new[] { new ZabbixHost { HostId = 42, HostName = "web-01" } });
await using (var projectionClient = ZabbixClient.CreateBuilder().UseFakeApi(projectionApi).Build())
{
    var rows = await projectionClient.Hosts.Where(h => h.Status == ZabbixHostStatus.Enabled)
        .Select(h => new HostRow(h.HostId, h.HostName)).ToListAsync().ConfigureAwait(false);
    var request = projectionApi.Calls.Single(c => c.Method == ZabbixApiMethod.HostGet).Parameters;
    if (rows.Count != 1 || rows[0] != new HostRow(42, "web-01") ||
        !request.GetProperty("filter").TryGetProperty("status", out _) ||
        !request.GetProperty("output").EnumerateArray().Any(x => x.GetString() == "host"))
    {
        Console.WriteLine("aot smoke: unexpected typed projection or request");
        return 1;
    }
    Console.WriteLine("api: named record projection");
}

// A write as callers shape it: the record a create's constructor builds and its lambda fills, with a host's interfaces
// (the first of each type the main one) and a tag from a pair, written by the generated JSON context; then sent, as a create
// and as a node's update.
var write = new ZabbixHostCreateRequest("smoke", [1UL]) { Interfaces = [ZabbixInterface.Agent(IPAddress.Loopback), ZabbixInterface.Agent("smoke.example")] };
write.Tags = [("env", "smoke")];
string written = JsonSerializer.Serialize(write, (System.Text.Json.Serialization.Metadata.JsonTypeInfo<ZabbixHostCreateRequest>)ZabbixJson.Options.GetTypeInfo(typeof(ZabbixHostCreateRequest)));
if (!written.Contains("""{"type":1,"ip":"127.0.0.1","dns":"","port":"10050","useip":1,"main":1}""", StringComparison.Ordinal)
    || !written.Contains("\"main\":0", StringComparison.Ordinal) || !written.Contains("""[{"tag":"env","value":"smoke"}]""", StringComparison.Ordinal))
{
    Console.WriteLine($"aot smoke: a host's create wrote {written}");
    return 1;
}
int beforeCreate = Volatile.Read(ref apiRetries);
try
{
    await client.Hosts.CreateAsync("smoke", [1UL], h => h.Tags = [("env", "smoke")]).ConfigureAwait(false);
}
catch (HttpRequestException e)
{
    Console.WriteLine($"create: {e.GetType().Name}");
}
// A write whose connection failed never left, so the gate retries it, as it retries a read.
if (Volatile.Read(ref apiRetries) - beforeCreate != 3)
{
    Console.WriteLine($"aot smoke: a write that never left was retried {Volatile.Read(ref apiRetries) - beforeCreate} times, not 3");
    return 1;
}
try
{
    await client.Items.ById(1).UpdateAsync(i => i.Delay = TimeSpan.FromMinutes(5)).ConfigureAwait(false);
}
catch (HttpRequestException e)
{
    Console.WriteLine($"update: {e.GetType().Name}");
}

// A count adds countOutput to the parameters it sends, a host's node is one type by id and by name with its items an indexer,
// and the client the container shares survives a caller's dispose.
try
{
    long count = await client.Hosts.CountAsync(q => q.Search.VisibleName = "smoke").ConfigureAwait(false);
    Console.WriteLine($"count: {count}");
}
catch (HttpRequestException e)
{
    Console.WriteLine($"count: {e.GetType().Name}");
}
ZabbixHostResource byId = client.Hosts.ById(10084);
if (byId.GetType() != client.Hosts.ByName("smoke").GetType() || byId.Items.ByKey("agent.ping").Key.ToString() != "agent.ping")
{
    Console.WriteLine("aot smoke: a host's node by id isn't the node its name reaches");
    return 1;
}
await client.DisposeAsync().ConfigureAwait(false);                       // the container's: it keeps running
try
{
    ZabbixValue? last = await byId.Items.ByKey("agent.ping").FindLastAsync().ConfigureAwait(false);
    Console.WriteLine($"node: {last}");
}
catch (HttpRequestException e)
{
    Console.WriteLine($"node: {e.GetType().Name}");
}

// The typed values as the generated JSON context writes and reads them: a get's fields and its sort, an item's key, its
// interval, its history and its allowed hosts, an interface's port from a macro, a proxy's port and timeout, a method, and an
// agent's schedule for an interval.
string queried = JsonSerializer.Serialize(
    new ZabbixHostGetParameters { Output = [ZabbixHostFields.HostId, ZabbixHostFields.VisibleName], Sort = [ZabbixHostFields.VisibleName.Descending(), ZabbixHostFields.HostId] },
    TypeInfo<ZabbixHostGetParameters>());
string itemWritten = JsonSerializer.Serialize(
    new ZabbixItemCreateRequest(1UL, "smoke", ZabbixItemType.Trapper, ZabbixItemKey.Create("smoke.key", "a", "b"), ZabbixItemValueType.Unsigned)
    {
        Delay = ZabbixInterval.Parse("1m;10s/1-5,09:00-18:00"),
        History = TimeSpan.FromDays(90),
        TrapperHosts = [IPNetwork.Parse("10.0.0.0/8"), IPAddress.IPv6Loopback, ZabbixPeer.Parse("{HOST.CONN}")],
    },
    TypeInfo<ZabbixItemCreateRequest>());
string portWritten = JsonSerializer.Serialize(ZabbixInterface.Agent(IPAddress.Loopback) with { Port = ZabbixPort.Parse("{$AGENT_PORT}") }, TypeInfo<ZabbixHostInterfaceRequest>());
ZabbixItem itemRead = JsonSerializer.Deserialize("""{"itemid":"7","key_":"vfs.fs.size[/,pfree]","delay":"{$DELAY}","history":"90d","trapper_hosts":"10.0.0.0/8, ::1"}""", TypeInfo<ZabbixItem>())!;
ZabbixProxy proxyRead = JsonSerializer.Deserialize("""{"proxyid":"3","port":10051,"timeout_zabbix_agent":"1y"}""", TypeInfo<ZabbixProxy>())!;
ZabbixHostGetParameters sortRead = JsonSerializer.Deserialize("""{"sortfield":["name","hostid"],"sortorder":["DESC"]}""", TypeInfo<ZabbixHostGetParameters>())!;
if (!queried.Contains("""{"output":["hostid","name"],"sortfield":["name","hostid"],"sortorder":["DESC","ASC"]}""", StringComparison.Ordinal)
    || !itemWritten.Contains("\"key_\":\"smoke.key[a,b]\"", StringComparison.Ordinal)
    || !itemWritten.Contains("\"delay\":\"1m;10s/1-5,09:00-18:00\"", StringComparison.Ordinal)
    || !itemWritten.Contains("\"history\":\"90d\"", StringComparison.Ordinal)
    || !itemWritten.Contains("\"trapper_hosts\":\"10.0.0.0/8,::1,{HOST.CONN}\"", StringComparison.Ordinal)
    || !portWritten.Contains("\"port\":\"{$AGENT_PORT}\"", StringComparison.Ordinal)
    || itemRead.Key?.Parameters is not ["/", "pfree"] || itemRead.Delay?.ToString() != "{$DELAY}" || itemRead.History?.Length != TimeSpan.FromDays(90)
    || proxyRead.Port?.Number != 10051 || proxyRead.TimeoutZabbixAgent?.Length != TimeSpan.FromDays(365)
    || ZabbixApiMethod.Parse("HOST.GET") != ZabbixApiMethod.HostGet || !ZabbixApiMethods.IsIdempotent(ZabbixApiMethod.HostGet)
    || itemRead.TrapperHosts is not [{ Network: { } block }, { Network: { } loopback }] || block != IPNetwork.Parse("10.0.0.0/8") || loopback != IPNetwork.Parse("::1/128")
    || sortRead.Sort is not [{ Direction: System.ComponentModel.ListSortDirection.Descending } name, { Direction: System.ComponentModel.ListSortDirection.Ascending } hostId]
    || name.Field != ZabbixHostFields.VisibleName || hostId.Field != ZabbixHostFields.HostId
    || ZabbixInterval.Parse("1h;10s/1-5,09:00-18:00").GetNextCheck(DateTimeOffset.Parse("2026-09-23T08:30:00Z", System.Globalization.CultureInfo.InvariantCulture), TimeZoneInfo.Utc) != DateTimeOffset.Parse("2026-09-23T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture))
{
    Console.WriteLine($"aot smoke: typed values wrote {queried}, {itemWritten}, {portWritten}");
    return 1;
}
Console.WriteLine("typed values: written and read");

// The API client its builder binds from configuration, on a container of its own: the generated binder (its Resilience
// subsection retries at once), the options' validator and the same HTTP pipeline as the registered client's, read with a token
// passed by position.
IConfiguration apiSection = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["Endpoint"] = "http://127.0.0.1:9/",
    ["MaxConnectionsPerServer"] = "4",
    ["Resilience:Retry:Delay"] = "00:00:00",
}).Build();
await using (ZabbixClient bound = ZabbixClient.CreateBuilder().Bind(apiSection).WithTimeout(ZabbixApiMethod.HostGet, TimeSpan.FromSeconds(30)).Build())
{
    if (bound.Endpoint.AbsoluteUri != "http://127.0.0.1:9/api_jsonrpc.php")
    {
        Console.WriteLine($"aot smoke: the builder bound the endpoint '{bound.Endpoint}'");
        return 1;
    }
    try
    {
        var hosts = await bound.Hosts.ListAsync(CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine($"built hosts: {hosts.Count}");
    }
    catch (HttpRequestException e)
    {
        Console.WriteLine($"built api: {e.GetType().Name}");
    }
}

await using var wire = new ZabbixWireClient(new ZabbixWireClientOptions { Server = "127.0.0.1:9", Resilience = { Request = { Retry = { Delay = TimeSpan.Zero } } } });
try
{
    await wire.SendAsync("smoke", new ZabbixItemKey<long>("smoke.key"), 1L, CancellationToken.None).ConfigureAwait(false);
}
catch (System.Net.Sockets.SocketException e)
{
    Console.WriteLine($"sender: {e.GetType().Name}");
}

// The registered client, and one its builder binds from configuration: the generated binder (Polly's retry options among
// them) and the options' validator, which builds the pipeline once.
IConfiguration wireSection = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["Server"] = "127.0.0.1:9",
    ["BatchSize"] = "10",
    ["Resilience:Request:Retry:Delay"] = "00:00:00",
    ["Resilience:Request:Retry:MaxRetryAttempts"] = "2",
}).Build();
ZabbixWireClient registered = provider.GetRequiredService<IZabbixWireClientFactory>().CreateClient("smoke");
int builtRetries = 0;
await using ZabbixWireClient built = ZabbixWireClient.CreateBuilder().Bind(wireSection).WithTimeout(TimeSpan.FromSeconds(5))
    .ConfigureResilience(resilience => resilience.Request.Retry.OnRetry = _ =>
    {
        Interlocked.Increment(ref builtRetries);
        return default;
    })
    .UseMeterFactory(provider.GetRequiredService<IMeterFactory>()).Build();
var bindings = new ServiceCollection();
bindings.AddZabbixWireClient("bound").Bind(wireSection);
await using (ServiceProvider bound = bindings.BuildServiceProvider())
{
    ZabbixWireClientOptions boundOptions = bound.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<ZabbixWireClientOptions>>().Get("bound");
    if (boundOptions is not { Server: "127.0.0.1:9", BatchSize: 10, Resilience.Request.Retry: { MaxRetryAttempts: 2, Delay.Ticks: 0 } })
    {
        Console.WriteLine($"aot smoke: the builder bound Server '{boundOptions.Server}', BatchSize {boundOptions.BatchSize} and {boundOptions.Resilience.Request.Retry.MaxRetryAttempts} retries");
        return 1;
    }
}
// A shared client outlives a caller's dispose: the container owns it.
await registered.DisposeAsync().ConfigureAwait(false);
foreach ((string kind, ZabbixWireClient sending) in new[] { ("registered", registered), ("built", built) })
{
    try
    {
        await sending.SendAsync("smoke", new ZabbixItemKey<long>("smoke.key"), 1L, CancellationToken.None).ConfigureAwait(false);
    }
    catch (System.Net.Sockets.SocketException e)
    {
        Console.WriteLine($"{kind} sender: {e.GetType().Name}");
    }
}
if ((registeredRetries, builtRetries) != (3, 2))
{
    Console.WriteLine($"aot smoke: the registered client retried {registeredRetries} times and the built one {builtRetries}, not 3 and 2");
    return 1;
}
Console.WriteLine($"wire retries: {registeredRetries} and {builtRetries}");

// The same without a container: a client built from the frontend's address, and an agent constructed directly.
await using (var direct = new ZabbixClient("http://127.0.0.1:9/", ZabbixCredential.Anonymous))
{
    try
    {
        Console.WriteLine($"api version: {await direct.GetApiVersionAsync().ConfigureAwait(false)}");
    }
    catch (HttpRequestException e)
    {
        Console.WriteLine($"direct api: {e.GetType().Name}");
    }
}
// The agents' builders, each over a container of its own: the generic verbs, a service the container builds for a poll
// and an item, the trapper the push agent starts after itself, and the items answered through the agent's table.
ZabbixItemKey<long> pending = new("smoke.pending");
ZabbixPushAgentBuilder pushing = ZabbixPushAgent.CreateBuilder("smoke")
    .AddServerActive("127.0.0.1:9")
    .WithTimeout(TimeSpan.FromSeconds(5))
    .WithCompression()
    .WithTrapper(t => t.ListenAnyIP(10098).AllowPeer(IPAddress.Loopback))
    .AddPoll(pending, TimeSpan.FromMinutes(1), (Counter counter) => counter.Value);
pushing.Services.AddSingleton(new Counter(5));
await using (ZabbixPushAgent relay = pushing.Build())
{
    await relay.StartAsync().ConfigureAwait(false);
    Console.WriteLine("push agent: started");
}

ZabbixActiveAgentBuilder answering = ZabbixActiveAgent.CreateBuilder("smoke")
    .AddServerActive("127.0.0.1:9")
    .AddItem(pending, (Counter counter) => counter.Value)
    .AddItem(new ZabbixItemKey<long>("smoke.length"), key => key[0].Length);
answering.Services.AddSingleton(new Counter(7));
await using (ZabbixActiveAgent active = answering.Build())
{
    string answered = (await active.Items.AnswerAsync(ZabbixItemKey.Parse("smoke.pending"), TimeSpan.FromSeconds(5)).ConfigureAwait(false)).Value ?? "";
    string length = (await active.Items.AnswerAsync(ZabbixItemKey.Parse("smoke.length[abc]"), TimeSpan.FromSeconds(5)).ConfigureAwait(false)).Value ?? "";
    if ((answered, length) != ("7", "3"))
    {
        Console.WriteLine($"aot smoke: the active agent answered '{answered}' and '{length}'");
        return 1;
    }
    Console.WriteLine("active agent: answered");
}

// An application's meter through the active agent: the metrics rule AddMeter writes, a histogram with advised buckets, its
// statistics answered from the interval the listener closed on its own timer, its series as discovery rows once the agent
// started, and those rows read back as discovery data.
using (Meter smokeMeter = new("Smoke.Meter"))
{
    Histogram<double> latency = smokeMeter.CreateHistogram("smoke.latency", "s", null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.1, 0.5, 1] });
    await using ZabbixActiveAgent metered = ZabbixActiveAgent.CreateBuilder("smoke-meters")
        .AddServerActive("127.0.0.1:9")
        .AddMeter("Smoke.Meter")
        .ConfigureMeters(meters => meters.Interval = TimeSpan.FromSeconds(1))
        .Build();
    foreach (double seconds in (double[])[0.05, 0.2, 0.3, 0.7]) latency.Record(seconds, new KeyValuePair<string, object?>("route", "/orders"));
    await metered.StartAsync().ConfigureAwait(false);
    string count = "", p95 = "", rows = "";
    for (DateTime deadline = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < deadline && count.Length == 0;)
    {
        await Task.Delay(50).ConfigureAwait(false);
        count = (await metered.Items.AnswerAsync(ZabbixItemKey.Parse("smoke.latency.count[/orders]"), TimeSpan.FromSeconds(5)).ConfigureAwait(false)).Value ?? "";
        p95 = (await metered.Items.AnswerAsync(ZabbixItemKey.Parse("smoke.latency.p95[/orders]"), TimeSpan.FromSeconds(5)).ConfigureAwait(false)).Value ?? "";
        rows = (await metered.Items.AnswerAsync(ZabbixItemKey.Parse("dotnet.meter.discovery[Smoke.Meter,smoke.latency]"), TimeSpan.FromSeconds(5)).ConfigureAwait(false)).Value ?? "";
    }
    // The 95th percentile interpolates to 0.9 in the bucket (0.5, 1] and is held to the greatest measurement.
    if ((count, p95) != ("4", "0.7") || !ZabbixDiscovery.TryParse(rows, out ZabbixDiscovery? discovered) || discovered is not [{ } row] || row["{#ROUTE}"] != "/orders"
        || !ZabbixDiscovery.Parse(discovered.ToString()).Equals(discovered))
    {
        Console.WriteLine($"aot smoke: the active agent's meters answered '{count}', '{p95}' and '{rows}'");
        return 1;
    }
    Console.WriteLine("active agent: answered its meters");
}

await using (ZabbixPassiveAgent passive = ZabbixPassiveAgent.CreateBuilder("smoke")
    .AllowPeer(System.Net.IPAddress.Loopback)
    .Listen(IPAddress.Loopback, 0)
    .AddItem(pending, () => 9L)
    .Build())
{
    await passive.StartAsync().ConfigureAwait(false);
    using var getter = new ZabbixWireClient();
    long polled = await getter.GetAgentItemAsync($"127.0.0.1:{((System.Net.IPEndPoint)passive.Listener!.LocalEndPoints[0]).Port}", pending, CancellationToken.None).ConfigureAwait(false);
    if (polled != 9)
    {
        Console.WriteLine($"aot smoke: the passive agent answered {polled}");
        return 1;
    }
    Console.WriteLine("passive agent: answered");
}

// A listener built on Kestrel's socket transport, a trapper answering it, and a value the wire client sends there.
Channel<ZabbixValue> trapped = Channel.CreateBounded<ZabbixValue>(new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.Wait });
await using (ZabbixListener listener = ZabbixListener.CreateBuilder()
    .Listen(new IPEndPoint(IPAddress.Loopback, 0))
    .AllowPeer(IPAddress.Loopback)
    .OnRequest(new ZabbixTrapper(trapped.Writer).Handler)
    .Build())
{
    await listener.StartAsync().ConfigureAwait(false);
    using var sending = new ZabbixWireClient($"127.0.0.1:{((IPEndPoint)listener.LocalEndPoints[0]).Port}");
    await sending.SendAsync("smoke", pending, 3L, CancellationToken.None).ConfigureAwait(false);
    if (!trapped.Reader.TryRead(out ZabbixValue? value) || value.Value != "3")
    {
        Console.WriteLine("aot smoke: the listener's trapper took nothing");
        return 1;
    }
    Console.WriteLine("listener: trapped");
}

// The proxies' builders: an active proxy whose server isn't there, which starts on the configuration it holds, and a
// passive proxy whose zabbix.stats answer is the builder's OnStatistics.
await using (ZabbixActiveProxy active = ZabbixActiveProxy.CreateBuilder("smoke")
    .WithServer("127.0.0.1:9")
    .Listen(IPAddress.Loopback, 0)
    .AllowPeer(IPAddress.Loopback)
    .UseMemoryStore()
    .Build())
{
    await active.StartAsync().ConfigureAwait(false);
    Console.WriteLine($"active proxy: started, holding configuration revision {active.Configuration.ConfigurationRevision}");
}

await using (ZabbixPassiveProxy passive = ZabbixPassiveProxy.CreateBuilder("smoke")
    .WithVersion("7.4")
    .Listen(IPAddress.Loopback, 0)
    .AllowServer(IPAddress.Loopback)
    .AllowPeer(IPAddress.Loopback)
    .OnStatistics((_, _) => ValueTask.FromResult<ZabbixServerStatistics?>(new ZabbixServerStatistics { HostCount = 1 }))
    .Build())
{
    await passive.StartAsync().ConfigureAwait(false);
    string stats = await AskAsync((IPEndPoint)passive.Listener!.LocalEndPoints[0], """{"request":"zabbix.stats"}""").ConfigureAwait(false);
    if (!stats.Contains("\"hosts\":1", StringComparison.Ordinal))
    {
        Console.WriteLine($"aot smoke: the passive proxy answered {stats}");
        return 1;
    }
    Console.WriteLine("passive proxy: answered");
}

// Certificates given as objects, on both ends: a passive proxy's trapper presents one, and the wire client sends to it with
// another, each trusting the authority given as a certificate, through SslStream and the connection verbs.
using (RSA authorityKey = RSA.Create(2048))
using (RSA serverKey = RSA.Create(2048))
using (RSA clientKey = RSA.Create(2048))
{
    var authorityRequest = new CertificateRequest("CN=Smoke CA", authorityKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    authorityRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
    authorityRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
    using X509Certificate2 authority = authorityRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    using X509Certificate2 serverCertificate = Issue(authority, serverKey, "CN=Smoke server", 1);
    using X509Certificate2 clientCertificate = Issue(authority, clientKey, "CN=Smoke client", 2);
    using X509Certificate2 trustAnchor = X509CertificateLoader.LoadCertificate(authority.RawData);
    X509Certificate2Collection trusted = [trustAnchor];
    await using ZabbixPassiveProxy secured = ZabbixPassiveProxy.CreateBuilder("smoke")
        .WithVersion("7.4")
        .Listen(IPAddress.Loopback, 0)
        .AllowServer(IPAddress.Loopback)
        .AllowPeer(IPAddress.Loopback)
        .WithCertificate(serverCertificate, trusted)
        .Build();
    await secured.StartAsync().ConfigureAwait(false);
    await using ZabbixWireClient certified = ZabbixWireClient.CreateBuilder()
        .WithServer(new DnsEndPoint("127.0.0.1", ((IPEndPoint)secured.Listener!.LocalEndPoints[0]).Port))
        .WithCertificate(clientCertificate, trusted)
        .WithPeerCertificateSubject("CN=Smoke server")
        .Build();
    // The proxy has no configuration, as no server gave it one, so it refuses the values: an answer that came through both
    // certificates.
    try
    {
        ZabbixSenderResponse answered = await certified.SendAsync("smoke", pending, 1L, CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine($"aot smoke: the certificate exchange answered {answered.Info}");
        return 1;
    }
    catch (ZabbixTrapperRefusedException unconfigured) when (unconfigured.Message.Contains("no configuration from the server yet", StringComparison.Ordinal))
    {
    }
    Console.WriteLine("certificate objects: exchanged");
}

// The bundled keys, answered with nothing else composed. A handler's failure comes back as the reason a key is not
// supported, so a member the trimmer dropped or a native call that does not bind would pass silently without this: every
// key here is one the platform this runs on answers, and a refusal fails the run.
ZabbixItemDictionary bundled = ZabbixItemDictionary.BuiltIn("smoke");
string file = Environment.ProcessPath ?? throw new InvalidOperationException("The probe has no path.");
string[] keys =
[
    "agent.ping",
    "agent.variant",
    "system.hostname",
    "system.localtime",
    "system.cpu.num",
    "system.cpu.discovery",
    "system.sw.arch",
    "system.hw.macaddr",
    "proc.num",
    "vfs.fs.discovery",
    "vfs.fs.get",
    $"vfs.file.exists[{file}]",
    $"vfs.file.size[{file}]",
    $"vfs.file.md5sum[{file}]",
    $"vfs.file.cksum[{file}]",
    $"vfs.dir.count[{Path.GetDirectoryName(file)}]",
    "net.if.discovery",
    "net.tcp.listen[10099]",
    "net.tcp.port[127.0.0.1,9]",
    "net.dns[,localhost,A]",
    $"vfs.file.time[{file},change]",
    $"vfs.file.owner[{file}]",
    $"vfs.file.get[{file}]",
    $"vfs.dir.get[{Path.GetDirectoryName(file)}]",
    $"vfs.dir.size[{Path.GetDirectoryName(file)},,,disk]",
    .. OperatingSystem.IsWindows()
        ? (string[])["vm.memory.size", "vm.memory.size[cached]", "vm.vmemory.size", "system.swap.size", "system.cpu.util", $"proc_info[{Path.GetFileName(file)},wkset]", $"proc_info[{Path.GetFileName(file)},io_read_b]", $"proc_info[{Path.GetFileName(file)},gdiobj]"]
        : ["vfs.fs.inode[/]", "system.uptime", "system.boottime", "system.cpu.load", "system.cpu.util", "system.swap.size", "kernel.maxfiles", "kernel.maxproc", "vm.memory.size", "vm.memory.size[used]"],
];
int refused = 0;
foreach (string text in keys)
{
    ZabbixAgentAnswer answer = await bundled.AnswerAsync(ZabbixItemKey.Parse(text), TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
    if (answer.IsSupported) continue;
    refused++;
    Console.WriteLine($"{text}: {answer.Error}");
}
if (refused != 0)
{
    Console.WriteLine($"aot smoke: {refused} of {keys.Length} bundled keys refused");
    return 1;
}
Console.WriteLine($"bundled: {keys.Length} keys answered");

// The wire's replies read into their models by the wire's own JSON context: a server's status and statistics, an item's
// test, a report's test and a webhook's test, over an exchange that answers as a 7.4 server does.
Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> serverAnswers = (request, _) =>
{
    using JsonDocument frame = JsonDocument.Parse(request);
    string reply = frame.RootElement.GetProperty("request").GetString() switch
    {
        "status.get" => """{"response":"success","data":{"template stats":[{"count":312}],"host stats":[{"attributes":{"proxyid":0,"status":0},"count":5},{"attributes":{"proxyid":0,"status":1},"count":1},{"attributes":{"proxyid":12,"status":0},"count":2}],"required performance":[{"attributes":{"proxyid":0},"count":"4.250000"}],"server stats":{"version":"7.4.15"}}}""",
        "zabbix.stats" => """{"response":"success","data":{"boottime":1700000000,"uptime":3600,"version":"7.4.15","wcache":{"values":{"all":10,"float":4}},"process":{"trapper":{"busy":{"avg":1.5,"max":3,"min":0},"idle":{"avg":98.5,"max":100,"min":97},"count":5}},"ha":[]}}""",
        "item.test" => """{"response":"success","data":{"item":{"result":"1","eol":"LF"},"preprocessing":{"steps":[{"result":"1"}],"result":"1"}}}""",
        "report.test" => """{"response":"success","data":{"recipients":[{"status":1,"recipient":"Admin"}]}}""",
        _ => """{"response":"success","data":"ok","debug":{"logs":[{"level":4,"ms":3,"message":"sent"}],"ms":12}}""",
    };
    return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(reply));
};
await using (var asking = new ZabbixWireClient(serverAnswers))
{
    ZabbixServerStatus status = await asking.GetStatusAsync().ConfigureAwait(false);
    ZabbixServerStatistics statistics = await asking.GetStatisticsAsync().ConfigureAwait(false);
    ZabbixItemTestResult tested = await asking.TestItemAsync(new ZabbixItemTestRequest(new ZabbixItemTestItem { Key = ZabbixItemKey.Parse("agent.ping"), ValueType = ZabbixItemValueType.Unsigned })).ConfigureAwait(false);
    ZabbixReportTestResult report = await asking.TestReportAsync(new ZabbixReportTestRequest("smoke", 1, 1)).ConfigureAwait(false);
    ZabbixAlertSendResult alert = await asking.SendAlertAsync(1, "ops", "s", "m").ConfigureAwait(false);
    if (status is not { TemplateCount: 312, EnabledHostCount: 5, DisabledHostCount: 1, RequiredPerformance: 4.25, Proxies: [{ ProxyId.Value: 12, EnabledHostCount: 2 }] }
        || status.Version != new Version(7, 4, 15)
        || statistics.Uptime != TimeSpan.FromHours(1) || statistics.Processes?["trapper"].Count != 5 || statistics.WriteCache?.Values?.FloatCount != 4
        || ((IZabbixAdditionalFields)statistics).AdditionalFields?.ContainsKey("ha") != true
        || tested.Preprocessing?.Result != "1" || report.Recipients is not [{ Status: 1 }]
        || alert.Log?.Elapsed != TimeSpan.FromMilliseconds(12) || alert.Value != "ok")
    {
        Console.WriteLine("aot smoke: a server wire reply didn't read into its model");
        return 1;
    }
}

// The API's replies the generated records read: a comparison with an empty one for [], a script's result, a token, and the
// frontend link of a record with a page.
ZabbixConfigurationComparison comparison = JsonSerializer.Deserialize("""{"templates":{"updated":[{"before":{"name":"a"},"after":{"name":"b"},"items":{"added":[{"after":{"key":"k"}}]}}]}}""", TypeInfo<ZabbixConfigurationComparison>())!;
ZabbixScriptExecuteResult executed = JsonSerializer.Deserialize("""{"response":"success","value":"pong","debug":{"logs":[{"level":3,"ms":1,"message":"m"}],"ms":2}}""", TypeInfo<ZabbixScriptExecuteResult>())!;
ZabbixSliReport sli = JsonSerializer.Deserialize("""{"periods":[{"period_from":1700000000,"period_to":1700086400}],"serviceids":["5"],"sli":[[{"uptime":86000,"downtime":400,"sli":99.5,"error_budget":-100,"excluded_downtimes":[]}]]}""", TypeInfo<ZabbixSliReport>())!;
Uri hostPage = new ZabbixFrontend(new Uri("https://zbx.example/"), new Version(7, 4)).UriFor(new ZabbixHost { HostId = 10084 });
if (comparison.Templates?.Updated?[0].Items?.Added?.Count != 1 || executed.Debug?.Elapsed != TimeSpan.FromMilliseconds(2)
    || sli.Sli?[0][0].Downtime != TimeSpan.FromSeconds(400) || sli.Sli[0][0].ErrorBudget != TimeSpan.FromSeconds(-100)
    || hostPage.AbsoluteUri != "https://zbx.example/zabbix.php?action=popup&popup=host.edit&hostid=10084")
{
    Console.WriteLine("aot smoke: an API reply didn't read into its record, or a record's page didn't link");
    return 1;
}

// The SDK's redactors, set on the application's redaction builder and activated by the container.
var redacting = new ServiceCollection();
redacting.AddRedaction(redaction => redaction.SetZabbixRedactors());
await using (ServiceProvider redactors = redacting.BuildServiceProvider())
{
    Microsoft.Extensions.Compliance.Redaction.IRedactorProvider provider2 = redactors.GetRequiredService<Microsoft.Extensions.Compliance.Redaction.IRedactorProvider>();
    if (provider2.GetRedactor(ZabbixDataClassifications.Secret).Redact("secret").Length != 0
        || provider2.GetRedactor(ZabbixDataClassifications.ItemKey).Redact("web.page.get[a,b]") != "web.page.get[***]")
    {
        Console.WriteLine("aot smoke: the SDK's redactors didn't redact");
        return 1;
    }
}

// The API client's doors on a slim host builder: a client from its connection string, the unnamed client from its row, every
// row of the document with a Resilience subsection, Bind(path), and the client's health check run once against the fake API.
Microsoft.AspNetCore.Builder.WebApplicationBuilder doors = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder();
doors.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["ConnectionStrings:smoke"] = "Endpoint=http://127.0.0.1:9/;ApiToken=" + new string('a', 64),
    ["Zabbix:Client:Endpoint"] = "http://127.0.0.1:9/",
    ["Zabbix:Clients:east:Endpoint"] = "http://127.0.0.1:9/",
    ["Zabbix:Clients:east:Resilience:Retry:MaxRetryAttempts"] = "1",
    ["Zabbix:Clients:west:Endpoint"] = "http://127.0.0.1:9/",
    ["Zabbix:Clients:west:Timeouts:host.get"] = "00:00:30",
    ["Probe:faked:ApplicationName"] = "aot-smoke",
});
doors.AddZabbixClient("smoke");
doors.AddZabbixClients();
var fakeApi = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, new[] { new ZabbixHostGroup { GroupId = 5, Name = "smoke" } });
doors.Services.AddZabbixClient("faked").BindConfiguration("Probe:faked").UseFakeApi(fakeApi);
doors.Services.AddHealthChecks().AddZabbixClient("faked");
await using (Microsoft.AspNetCore.Builder.WebApplication host = doors.Build())
{
    var endpoint = new Uri("http://127.0.0.1:9/api_jsonrpc.php");
    bool resolved = host.Services.GetRequiredKeyedService<ZabbixClient>("smoke").Endpoint == endpoint
        && host.Services.GetRequiredService<ZabbixClient>().Endpoint == endpoint
        && host.Services.GetRequiredKeyedService<ZabbixClient>("east").Endpoint == endpoint
        && host.Services.GetRequiredKeyedService<ZabbixClient>("west").Endpoint == endpoint;
    Microsoft.Extensions.Diagnostics.HealthChecks.HealthReport report = await host.Services
        .GetRequiredService<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckService>().CheckHealthAsync().ConfigureAwait(false);
    if (!resolved || report.Status != Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy || fakeApi.Calls.Count == 0)
    {
        Console.WriteLine($"aot smoke: the host builder's doors resolved {resolved}, and the health check answered {report.Status} after {fakeApi.Calls.Count} call(s)");
        return 1;
    }
    Console.WriteLine("api doors: connection string, unnamed row, every row, Bind(path), health check");

    // A batch: two typed calls in one request, each read with its own type information, one refused alone; the batch lists
    // both, and is disposed.
    await using ZabbixBatch batch = host.Services.GetRequiredKeyedService<ZabbixClient>("faked").CreateBatch();
    ZabbixBatchCall<IReadOnlyList<ZabbixHostGroup>> groups = batch.Add(z => z.HostGroups.ListAsync(q => q.Filter.Name = ["smoke"]));
    ZabbixBatchCall<JsonElement> unknown = batch.Add(z => z.SendAsync(new ZabbixApiMethod("probe.nothing"), "{}"));
    await batch.SendAsync().ConfigureAwait(false);
    if (groups.Value.Count != 1 || groups.Value[0].Name != "smoke" || unknown.Exception is not ZabbixApiException { Kind: ZabbixApiErrorKind.MethodNotFound }
        || batch.Calls.Count(call => call.Exception is not null) != 1)
    {
        Console.WriteLine($"aot smoke: the batch read {groups.Value.Count} group(s), and its refused call ended with {unknown.Exception?.GetType().Name ?? "no failure"}");
        return 1;
    }
    Console.WriteLine("api batch: two calls in one request, each with its own answer");
}

// The connector's endpoint on a slim web host: its options from AddZabbixConnector, and a handler that takes a service
// from the request's scope. One posted line is answered 200 once the handler took it.
Microsoft.AspNetCore.Builder.WebApplicationBuilder web = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder();
web.WebHost.UseUrls("http://127.0.0.1:0");
web.Services.AddScoped(_ => new ConnectorInbox()).AddZabbixConnector(options => options.AllowAnonymous = true);
await using (Microsoft.AspNetCore.Builder.WebApplication site = web.Build())
{
    int received = 0;
    site.MapZabbixConnector("/zabbix/connector", (ConnectorInbox inbox, IReadOnlyList<Community.Zabbix.ZabbixConnectorRecord> records, CancellationToken _) =>
    {
        Interlocked.Add(ref received, inbox.Take(records));
        return ValueTask.CompletedTask;
    });
    await site.StartAsync().ConfigureAwait(false);
    string address = site.Urls.First();
    using var http = new HttpClient();
    using var line = new StringContent("""{"clock":1700000001,"ns":0,"value":1,"eventid":77,"name":"smoke","severity":3,"hosts":[],"groups":[],"tags":[]}""", Encoding.UTF8, "application/x-ndjson");
    using HttpResponseMessage posted = await http.PostAsync(new Uri(address + "/zabbix/connector"), line).ConfigureAwait(false);
    await site.StopAsync().ConfigureAwait(false);
    if (posted.StatusCode != HttpStatusCode.OK || received != 1)
    {
        Console.WriteLine($"aot smoke: the connector answered {(int)posted.StatusCode} with {received} record(s) taken");
        return 1;
    }
    Console.WriteLine("connector: took a line");
}

Console.WriteLine("aot smoke: ok");
return 0;

// The generated JSON context's contract for one of its types, as ZabbixJson.Options resolves it.
static JsonTypeInfo<T> TypeInfo<T>() => (JsonTypeInfo<T>)ZabbixJson.Options.GetTypeInfo(typeof(T));

// One request in Zabbix's framing (ZBXD, flags 1, a little-endian length and four reserved bytes), and the one reply.
static async Task<string> AskAsync(IPEndPoint endPoint, string request)
{
    using var client = new TcpClient();
    await client.ConnectAsync(endPoint).ConfigureAwait(false);
    NetworkStream stream = client.GetStream();
    byte[] payload = Encoding.UTF8.GetBytes(request);
    byte[] frame = new byte[13 + payload.Length];
    "ZBXD\u0001"u8.CopyTo(frame);
    BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(5), payload.Length);
    payload.CopyTo(frame, 13);
    await stream.WriteAsync(frame).ConfigureAwait(false);
    byte[] header = new byte[13];
    await stream.ReadExactlyAsync(header).ConfigureAwait(false);
    byte[] reply = new byte[BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(5))];
    await stream.ReadExactlyAsync(reply).ConfigureAwait(false);
    return Encoding.UTF8.GetString(reply);
}

// A certificate the authority issued for the key, with the key, as an application holds one from a vault.
static X509Certificate2 Issue(X509Certificate2 authority, RSA key, string subject, byte serial)
{
    var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
    using X509Certificate2 issued = request.Create(authority, authority.NotBefore, authority.NotAfter, [serial, 7, 7]);
    return issued.CopyWithPrivateKey(key);
}

internal sealed record HostRow(ZabbixHostId? HostId, string? HostName);

/// <summary>A service a poll and an item read from the agent's container.</summary>
/// <param name="value">The count.</param>

internal sealed class Counter(long value)
{
    public long Value => value;
}

sealed class ConnectorInbox
{
    private int _taken;

    public int Take(IReadOnlyList<Community.Zabbix.ZabbixConnectorRecord> records) => _taken += records.Count;
}
