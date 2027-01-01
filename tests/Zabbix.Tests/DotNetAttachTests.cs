// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Text.Json;
using Community.Zabbix.DotNet;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The attach path against real runtimes: a child program the test compiles and starts (<see cref="DotNetTarget"/>), found by
/// its diagnostics port, probed with the package's own client, read over an EventPipe session parsed by TraceEvent. Its
/// facts, its runtime's meter and its own four kinds of instrument; the runtime's event counters mapped, as a .NET 8 runtime
/// gives them; another tool's shared session read at its pace; an exit; a shared name; a .NET 8 child where that runtime is
/// installed; an ASP.NET Core child's routes through <c>dotnet.app.get</c>, as the ASP.NET Core template reads them; and the
/// agent's own process read in-process, never attached to.
/// </summary>
[Trait("Category", "Process")]
public sealed class DotNetAttachTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Unique() => "zbx-target-" + Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task Discovery_lists_the_child_and_its_info_has_its_runtime_s_facts()
    {
        await using DotNetTarget child = await DotNetTarget.StartAsync(Unique());
        await using Agent agent = Agent.Create([child.Name]);

        IReadOnlyDictionary<string, string> row = await EventuallyAsync(async () =>
            (await agent.DiscoverAsync()).FirstOrDefault(found => found["{#DOTNET.APP}"] == child.Name), "the child in discovery");
        JsonElement info = await EventuallyValueAsync(async () =>
        {
            JsonElement read = DotNetTesting.Json((await agent.AskAsync($"dotnet.app.info[{child.Name}]")).Value!);
            return read.TryGetProperty("processorCount", out _) && read.TryGetProperty("gc", out _) ? (JsonElement?)read : null;
        }, "the runtime's processor count and GC switches");

        Assert.Equal(child.ProcessId.ToString(CultureInfo.InvariantCulture), row["{#DOTNET.PID}"]);
        Assert.StartsWith(System.Environment.Version.Major + ".", row["{#DOTNET.RUNTIME}"], StringComparison.Ordinal);
        Assert.Equal((child.Name, "attach", "Target"), (info.GetProperty("serviceName").GetString(), info.GetProperty("source").GetString(), info.GetProperty("entryAssembly").GetString()));
        Assert.Equal(Os(), info.GetProperty("os").GetString());
        Assert.True(info.TryGetProperty("startTime", out _));
        Assert.Equal((false, true, "configuration"), (info.GetProperty("gc").GetProperty("server").GetBoolean(), info.GetProperty("gc").GetProperty("concurrent").GetBoolean(),
            info.GetProperty("gc").GetProperty("from").GetString()));
        Assert.Equal(System.Environment.ProcessorCount, info.GetProperty("processorCount").GetInt32());
        Assert.False(info.TryGetProperty("commandLine", out _));
    }

    [Fact]
    public async Task The_child_s_metrics_carry_the_runtime_s_meter_and_its_four_kinds_of_instrument()
    {
        await using DotNetTarget child = await DotNetTarget.StartAsync(Unique());
        await using Agent agent = Agent.Create([child.Name]);
        await agent.DiscoverAsync();

        JsonElement instruments = await InstrumentsAsync(agent, child.Name, "target.requests", "target.active", "target.temperature", "target.latency", "dotnet.gc.collections");
        string? requests = await EventuallyAsync(async () => (await agent.AskAsync($"dotnet.metric[{child.Name},target.requests,orders]")).Value, "one series of the counter");
        string? p95 = await EventuallyAsync(async () => (await agent.AskAsync($"dotnet.metric[{child.Name},target.latency.p95]")).Value, "the histogram's 95th percentile");
        ZabbixAgentAnswer least = await agent.AskAsync($"dotnet.metric[{child.Name},target.latency.min]");

        Assert.Equal(["counter", "updowncounter", "gauge", "histogram"], new[] { "target.requests", "target.active", "target.temperature", "target.latency" }
            .Select(name => instruments.GetProperty(name).GetProperty("kind").GetString()));
        Assert.Equal("System.Runtime", instruments.GetProperty("dotnet.gc.collections").GetProperty("meter").GetString());
        Assert.True(long.Parse(requests!, CultureInfo.InvariantCulture) > 0);
        Assert.InRange(double.Parse(p95!, CultureInfo.InvariantCulture), 0.249, 0.251);
        Assert.StartsWith("An attached application's runtime gives no minimum", least.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Read_from_its_event_counters_as_a_NET_8_runtime_gives_them_a_child_has_every_mapped_instrument()
    {
        await using DotNetTarget child = await DotNetTarget.StartAsync(Unique());
        await using Agent agent = Agent.Create([child.Name], planAs: 8);
        await agent.DiscoverAsync();

        string[] mapped =
        [
            "dotnet.gc.collections", "dotnet.process.memory.working_set", "dotnet.gc.last_collection.memory.committed_size", "dotnet.gc.last_collection.heap.size",
            "dotnet.gc.heap.total_allocated", "dotnet.gc.pause.time", "dotnet.exceptions", "dotnet.monitor.lock_contentions", "dotnet.thread_pool.thread.count",
            "dotnet.thread_pool.queue.length", "dotnet.thread_pool.work_item.count", "dotnet.timer.count", "dotnet.assembly.count", "dotnet.jit.compiled_il.size",
            "dotnet.jit.compiled_methods", "dotnet.jit.compilation.time", "dotnet.process.cpu.count", "cpu-usage", "time-in-gc", "gc-heap-size", "gc-fragmentation", "gen-0-gc-budget",
        ];
        JsonElement instruments = await InstrumentsAsync(agent, child.Name, mapped);

        Assert.All(mapped, name => Assert.Equal("System.Runtime", instruments.GetProperty(name).GetProperty("meter").GetString()));
        Assert.Equal("%", instruments.GetProperty("cpu-usage").GetProperty("unit").GetString());
        Assert.Equal(["gen0", "gen1", "gen2", "loh", "poh"], instruments.GetProperty("dotnet.gc.last_collection.heap.size").GetProperty("series").EnumerateArray()
            .Select(series => series.GetProperty("tags").GetProperty("gc.heap.generation").GetString()));
        Assert.True(instruments.GetProperty("dotnet.process.memory.working_set").GetProperty("series")[0].GetProperty("value").GetInt64() > 1_000_000);
    }

    [Fact]
    public async Task Another_tool_s_shared_session_is_read_at_its_pace_and_the_runtime_from_its_counters()
    {
        await using DotNetTarget child = await DotNetTarget.StartAsync(Unique());
        await using Agent agent = Agent.Create([child.Name]);
        IReadOnlyDictionary<string, string> row = await EventuallyAsync(async () => (await agent.DiscoverAsync()).FirstOrDefault(found => found["{#DOTNET.APP}"] == child.Name), "the child");
        ZabbixDotNetEndpoint endpoint = Assert.Single(ZabbixDotNetEndpointScanner.ForThisProcess().Scan(), port => port.ProcessId == child.ProcessId);
        DiagnosticsClientConnector other = await DiagnosticsClientConnector.FromDiagnosticPort(endpoint.Address + ",connect", Ct);
        EventPipeSession otherSession = await other.Instance.StartEventPipeSessionAsync(new EventPipeSessionConfiguration(
            [new EventPipeProvider("System.Diagnostics.Metrics", EventLevel.Informational, 0x2, new Dictionary<string, string>
            {
                ["SessionId"] = "SHARED", ["ClientId"] = Guid.NewGuid().ToString(), ["Metrics"] = DotNetTarget.MeterName, ["RefreshInterval"] = "2", ["MaxTimeSeries"] = "1000", ["MaxHistograms"] = "20",
            })], 16, rundownKeyword: 0, requestStackwalk: false), Ct);
        Task draining = DrainAsync(otherSession);
        try
        {
            JsonElement instruments = await InstrumentsAsync(agent, child.Name, "target.requests", "dotnet.gc.collections");
            JsonElement metrics = DotNetTesting.Json((await agent.AskAsync($"dotnet.app.info[{child.Name}]")).Value!).GetProperty("metrics");

            Assert.Equal(("shared", 2), (metrics.GetProperty("state").GetString(), metrics.GetProperty("otherInterval").GetInt32()));
            Assert.Equal("meters+eventcounters", metrics.GetProperty("from").GetString());
            Assert.Equal("System.Runtime", instruments.GetProperty("dotnet.gc.collections").GetProperty("meter").GetString());
            Assert.Contains("every 2 s", (await agent.Logs.EventAsync(logged => logged.Id.Id == 8103)).Message, StringComparison.Ordinal);
            Assert.NotNull(row);
        }
        finally
        {
            await otherSession.StopAsync(Ct);
            await draining.WaitAsync(DotNetTesting.Guard, Ct);
            otherSession.Dispose();
            await other.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_child_that_exits_leaves_discovery_and_answers_that_it_exited()
    {
        DotNetTarget child = await DotNetTarget.StartAsync(Unique());
        await using Agent agent = Agent.Create([child.Name]);
        await agent.DiscoverAsync();
        await InstrumentsAsync(agent, child.Name, "target.requests");

        int pid = child.ProcessId;
        await child.DisposeAsync();
        string error = await EventuallyAsync(async () => (await agent.AskAsync($"dotnet.app.metrics[{child.Name}]")).Error is { } exited && exited.Contains("exited at", StringComparison.Ordinal) ? exited : null,
            "the application's tombstone");

        Assert.StartsWith($"{child.Name} (process {pid}) exited at ", error, StringComparison.Ordinal);
        Assert.DoesNotContain(await agent.DiscoverAsync(), found => found["{#DOTNET.APP}"] == child.Name);
        Assert.Contains("its process exited", (await agent.Logs.EventAsync(logged => logged.Id.Id == 8101)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_child_named_like_a_running_one_is_told_apart_by_its_process_id()
    {
        string name = Unique();
        await using DotNetTarget first = await DotNetTarget.StartAsync(name);
        await using Agent agent = Agent.Create([name + "*"]);
        await EventuallyAsync(async () => (await agent.DiscoverAsync()).FirstOrDefault(found => found["{#DOTNET.APP}"] == name), "the first child");
        await using DotNetTarget second = await DotNetTarget.StartAsync(name);

        string newcomer = name + "@" + second.ProcessId.ToString(CultureInfo.InvariantCulture);
        IReadOnlyDictionary<string, string> row = await EventuallyAsync(async () => (await agent.DiscoverAsync()).FirstOrDefault(found => found["{#DOTNET.APP}"] == newcomer), "the second child");

        Assert.Equal(second.ProcessId.ToString(CultureInfo.InvariantCulture), row["{#DOTNET.PID}"]);
        Assert.Single(agent.Logs.Events(logged => logged.Id.Id == 8005));
    }

    [Fact]
    public async Task A_NET_8_child_is_read_from_its_runtime_s_counters_and_its_meter_through_the_shared_session()
    {
        Assert.SkipWhen(DotNetTarget.Net8Framework is null, "No .NET 8 runtime beside the running one: the test needs one in the root of the .NET the tests run on.");
        await using DotNetTarget child = await DotNetTarget.StartAsync(Unique(), DotNetTarget.Net8Framework);
        await using Agent agent = Agent.Create([child.Name]);

        IReadOnlyDictionary<string, string> row = await EventuallyAsync(async () => (await agent.DiscoverAsync()).FirstOrDefault(found => found["{#DOTNET.APP}"] == child.Name), "the child");
        JsonElement instruments = await InstrumentsAsync(agent, child.Name, "dotnet.gc.collections", "dotnet.process.memory.working_set", "cpu-usage", "target.requests", "target.latency");
        JsonElement latency = instruments.GetProperty("target.latency").GetProperty("series")[0];

        Assert.StartsWith("8.0.", row["{#DOTNET.RUNTIME}"], StringComparison.Ordinal);
        Assert.Equal("System.Runtime", instruments.GetProperty("dotnet.gc.collections").GetProperty("meter").GetString());
        Assert.True(latency.TryGetProperty("count", out _));
        Assert.False(latency.TryGetProperty("min", out _));
    }

    [Fact]
    public async Task An_ASP_NET_Core_child_s_routes_reach_dotnet_app_get_with_their_counts_sums_and_95th_percentiles()
    {
        await using DotNetTarget child = await DotNetTarget.StartAspNetCoreAsync(Unique());
        await using Agent agent = Agent.Create([child.Name]);
        string key = $"dotnet.app.get[^{System.Text.RegularExpressions.Regex.Escape(child.Name)}$,,{AspNetCoreTemplate.HostingMeter},{AspNetCoreTemplate.KestrelMeter}]";
        await EventuallyAsync(async () => (await agent.DiscoverAsync()).FirstOrDefault(found => found["{#DOTNET.APP}"] == child.Name), "the child");

        // The session starts with the first key that names the child, and counts only the requests that come after it.
        await EventuallyValueAsync(async () => (await agent.AskAsync(key)).Value is { } json && DotNetTesting.Json(json)[0].TryGetProperty("collected", out _) ? true : (bool?)null,
            "the child's first interval");
        using var client = new HttpClient { BaseAddress = child.Address };
        for (int i = 0; i < 6; i++) Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync(new Uri("/orders/" + i, UriKind.Relative), Ct)).StatusCode);
        for (int i = 0; i < 3; i++) Assert.Equal(System.Net.HttpStatusCode.InternalServerError, (await client.GetAsync(new Uri("/fail", UriKind.Relative), Ct)).StatusCode);
        JsonElement master = await EventuallyValueAsync<JsonElement>(async () =>
        {
            ZabbixAgentAnswer answer = await agent.AskAsync(key);
            Assert.True(answer.IsSupported, answer.Error);
            if (answer.Value is not { } json) return null; // discovery is still probing, retry within the same budget
            JsonElement read = DotNetTesting.Json(json);
            return Count(AspNetCoreTemplate.RouteData(read, child.Name, "/orders/{id}")) == 6 && Count(AspNetCoreTemplate.RouteData(read, child.Name, "/fail")) == 3 ? read : (JsonElement?)null;
        }, "the routes' six and three requests");
        // An interval's 95th percentile is the runtime's own for the requests of that interval: one more request gives one.
        double p95 = await EventuallyValueAsync<double>(async () =>
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync(new Uri("/orders/p", UriKind.Relative), Ct)).StatusCode);
            ZabbixAgentAnswer answer = await agent.AskAsync(key);
            Assert.True(answer.IsSupported, answer.Error);
            if (answer.Value is not { } json) return null; // discovery is still probing, retry within the same budget
            JsonElement read = DotNetTesting.Json(json);
            return AspNetCoreTemplate.RouteData(read, child.Name, "/orders/{id}") is { } orders ? new AspNetCorePath(null, "p95", AspNetCoreStatus.Answered, "max", null).Find(orders) : null;
        }, "a 95th percentile of the orders route");

        Assert.Equal([child.Name], AspNetCoreTemplate.ApplicationRows(master));
        Assert.Equal([(child.Name, "/fail"), (child.Name, "/orders/{id}")], AspNetCoreTemplate.RouteRows(master).Order());
        Assert.Equal(3, new AspNetCorePath(null, "count", AspNetCoreStatus.ServerError, "sum", "0").Find(AspNetCoreTemplate.RouteData(master, child.Name, "/fail")!.Value));
        Assert.True(new AspNetCorePath(null, "sum", AspNetCoreStatus.Any, "sum", "0").Find(AspNetCoreTemplate.RouteData(master, child.Name, "/orders/{id}")!.Value) > 0);
        Assert.True(p95 > 0);
        Assert.True(new AspNetCorePath("kestrel.active_connections", "value", AspNetCoreStatus.Any, "sum", null).Find(AspNetCoreTemplate.ApplicationData(master, child.Name)!.Value) is not null);
    }

    [Fact]
    public async Task The_agent_s_own_process_is_never_attached_to_and_answers_in_process()
    {
        await using DotNetTarget child = await DotNetTarget.StartAsync(Unique());
        using ILoggerFactory quiet = LoggerFactory.Create(_ => { });
        string own = ZabbixDotNetApplicationItems.OwnProcess("web-01", quiet.CreateLogger("own")).Name;
        await using Agent agent = Agent.Create([child.Name, own]);

        List<IReadOnlyDictionary<string, string>> rows = await EventuallyAsync(async () =>
        {
            List<IReadOnlyDictionary<string, string>> found = [.. await agent.DiscoverAsync()];
            return found.Any(row => row["{#DOTNET.APP}"] == child.Name) ? found : null;
        }, "the child and the agent's own process");
        await InstrumentsAsync(agent, child.Name, "target.requests");
        string ownMetrics = await EventuallyAsync(async () => (await agent.AskAsync("dotnet.app.metrics")).Value, "the own process's first interval");

        Assert.Single(rows, row => row["{#DOTNET.PID}"] == System.Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        Assert.Contains("dotnet.gc.collections", ownMetrics, StringComparison.Ordinal);
        Assert.DoesNotContain(System.Environment.ProcessId, agent.Attached);
        Assert.Contains(child.ProcessId, agent.Attached);
    }

    // Another tool reads its session's stream to its end, as it must for the session's buffer not to fill.
    private static async Task DrainAsync(EventPipeSession session)
    {
        byte[] buffer = new byte[64 * 1024];
        while (await session.EventStream.ReadAsync(buffer, Ct) > 0)
        {
        }
    }

    private static string Os() => OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsWindows() ? "Windows" : "Linux";

    // The requests a route's series counted, or -1 when it has none.
    private static double Count(JsonElement? series) => series is { } found ? new AspNetCorePath(null, "count", AspNetCoreStatus.Any, "sum", "0").Find(found) ?? -1 : -1;

    // The application's instruments once each of these names has a series.
    private static Task<JsonElement> InstrumentsAsync(Agent agent, string application, params string[] names)
        => EventuallyValueAsync<JsonElement>(async () =>
        {
            ZabbixAgentAnswer answer = await agent.AskAsync($"dotnet.app.metrics[{application}]");
            if (answer.Value is not { } json) return null;
            JsonElement instruments = DotNetTesting.Json(json).GetProperty("instruments");
            return names.All(name => instruments.TryGetProperty(name, out _)) ? instruments : (JsonElement?)null;
        }, $"{string.Join(", ", names)} in {application}'s metrics");

    // A real process reports on its own schedule: the wait is on what the agent answers, bounded, never a fixed sleep.
    private static async Task<T> EventuallyAsync<T>(Func<Task<T?>> probe, string awaited) where T : class
    {
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            if (await probe() is { } value) return value;
            if (TimeProvider.System.GetElapsedTime(start) > Budget) Assert.Fail($"waited {Budget.TotalSeconds:0} s for {awaited}");
            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
        }
    }

    private static async Task<T> EventuallyValueAsync<T>(Func<Task<T?>> probe, string awaited) where T : struct
    {
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            if (await probe() is { } value) return value;
            if (TimeProvider.System.GetElapsedTime(start) > Budget) Assert.Fail($"waited {Budget.TotalSeconds:0} s for {awaited}");
            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
        }
    }

    /// <summary>The agent's keys over the real scan, probe and sessions, for the named applications, with a 1-second interval.</summary>
    private sealed class Agent : IAsyncDisposable
    {
        private readonly ILoggerFactory _loggers;
        private readonly ZabbixDotNetApplicationItems _items;
        private readonly Recording _sessions;

        private Agent(ILoggerFactory loggers, FakeLogCollector logs, ZabbixDotNetApplicationItems items, Recording sessions)
        {
            _loggers = loggers;
            Logs = logs;
            _items = items;
            _sessions = sessions;
        }

        public FakeLogCollector Logs { get; }

        /// <summary>The process ids a session was started on.</summary>
        public IReadOnlyCollection<int> Attached => [.. _sessions.Attached];

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The provider owns the registry it's given; the agent disposes the provider.")]
        public static Agent Create(string[] applications, int? planAs = null)
        {
            (ILoggerFactory loggers, FakeLogCollector logs) = DotNetTesting.Logging();
            ZabbixDotNetSettings settings = DotNetTesting.Settings(options =>
            {
                foreach (string application in applications) options.Applications.Add(application);
                options.MeterNames.Add(DotNetTarget.MeterName);
                options.Meters.Interval = TimeSpan.FromSeconds(1);
            });
            var sessions = new Recording(new ZabbixDotNetEventPipeSessions(TimeProvider.System), settings, planAs);
            var registry = new ZabbixDotNetApplicationRegistry("web-01", settings, ZabbixDotNetApplicationItems.OwnProcess("web-01", loggers.CreateLogger("own")), TimeProvider.System, loggers,
                ZabbixDotNetEndpointScanner.ForThisProcess(), new ZabbixDotNetIpcProbe(TimeProvider.System, TimeSpan.FromSeconds(5)), sessions);
            return new Agent(loggers, logs, new ZabbixDotNetApplicationItems(registry), sessions);
        }

        public async Task<ZabbixAgentAnswer> AskAsync(string key) => await _items.GetValueAsync(ZabbixItemKey.Parse(key), Ct);

        public async Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> DiscoverAsync()
            => (await AskAsync("dotnet.app.discovery")).Value is { } json ? [.. ZabbixDiscovery.Parse(json)] : [];

        public async ValueTask DisposeAsync()
        {
            await _items.DisposeAsync();
            _loggers.Dispose();
        }
    }

    /// <summary>The real sessions, the process ids they start on recorded, and a plan made as for another runtime when asked.</summary>
    private sealed class Recording(IZabbixDotNetSessionFactory real, ZabbixDotNetSettings settings, int? planAs) : IZabbixDotNetSessionFactory
    {
        public ConcurrentBag<int> Attached { get; } = [];

        public Task<IZabbixDotNetSession> StartAsync(ZabbixDotNetEndpoint endpoint, ZabbixDotNetSessionPlan plan, Action<ZabbixDotNetEvent> sink, CancellationToken cancellationToken)
        {
            Attached.Add(endpoint.ProcessId);
            return real.StartAsync(endpoint, planAs is { } major ? ZabbixDotNetSessionPlan.For(major, settings, countersForced: false) : plan, sink, cancellationToken);
        }
    }
}
