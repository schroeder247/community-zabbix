// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using Community.Zabbix.DotNet;
using Community.Zabbix.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>How a metric path reduces an instrument's series to one value.</summary>
internal enum DotNetTemplateSeries
{
    /// <summary>The first series: an instrument without tags has one.</summary>
    First,

    /// <summary>Every series, summed.</summary>
    Sum,

    /// <summary>The series whose tag has a value.</summary>
    Tagged,
}

/// <summary>
/// A value of <c>dotnet.app.metrics</c>' JSON as data: an instrument, a tag filter, a field, and how the series are reduced.
/// The template's JSONPath is its <see cref="Text"/>; the tests walk the same path through the package's real JSON.
/// </summary>
/// <param name="Instrument">The instrument's name.</param>
/// <param name="Series">How its series are reduced.</param>
/// <param name="Tag">The tag of <see cref="DotNetTemplateSeries.Tagged"/>.</param>
/// <param name="TagValue">That tag's value.</param>
internal sealed record DotNetTemplateMetric(string Instrument, DotNetTemplateSeries Series = DotNetTemplateSeries.First, string? Tag = null, string? TagValue = null) : IZabbixTemplatePath
{
    /// <summary>The JSONPath's step: a path that finds nothing discards the value, so the item keeps its last one.</summary>
    public ZabbixTemplateStep Step => ZabbixTemplateStep.JsonPath(Text);

    /// <summary>The JSONPath: bracketed names, since instrument and tag names hold dots, and a filter's value in double quotes.</summary>
    public string Text => Series switch
    {
        DotNetTemplateSeries.Sum => $"$.instruments['{Instrument}'].series[*].value.sum()",
        DotNetTemplateSeries.Tagged => $"$.instruments['{Instrument}'].series[?(@.tags['{Tag}'] == \"{TagValue}\")].value.first()",
        _ => $"$.instruments['{Instrument}'].series[0].value",
    };

    /// <summary>The value the path finds in <paramref name="metrics"/>, or null where Zabbix's JSONPath would find nothing.</summary>
    /// <param name="metrics">The root of <c>dotnet.app.metrics</c>' JSON.</param>
    /// <returns>The value.</returns>
    public double? Find(JsonElement metrics)
    {
        if (!metrics.GetProperty("instruments").TryGetProperty(Instrument, out JsonElement instrument)) return null;
        List<JsonElement> series = [.. instrument.GetProperty("series").EnumerateArray()];
        if (Series == DotNetTemplateSeries.Tagged)
            series = [.. series.Where(one => one.GetProperty("tags").TryGetProperty(Tag!, out JsonElement value) && value.GetString() == TagValue)];
        List<double> values = [.. series.Select(one => one.TryGetProperty("value", out JsonElement value) ? value.GetDouble() : double.NaN)];
        if (values.Count == 0 || values.Any(double.IsNaN)) return null;
        return Series == DotNetTemplateSeries.Sum ? values.Sum() : values[0];
    }
}

/// <summary>
/// The ".NET applications by SDK agent" templates, passive and active (docs/adr/0016-dotnet-application-monitoring.md, §4),
/// as data: the keys come from the package's own constants and the instruments from its counter map, so a renamed key or
/// instrument changes the template, and <c>DotNetTemplateTests</c> holds the committed files to what this writes.
/// <c>tools/regenerate-templates.sh</c> writes them to <c>templates/dotnet-applications/</c>.
/// </summary>
/// <remarks>
/// The YAML is Zabbix's 7.0 export format, which 7.4 and 8.0 convert as they import it. The items people use are dependent
/// items of <c>dotnet.app.metrics</c>, so one collection per interval feeds them all; <c>dotnet.app.info</c> feeds the facts,
/// and <c>dotnet.app.running</c> says whether an application runs. Before .NET 9 the CPU comes from the runtime's
/// <c>cpu-usage</c> counter, and before .NET 8 the GC's pause time from <c>time-in-gc</c>: overrides on
/// <c>{#DOTNET.RUNTIME}</c> swap those prototypes in, by name, since an override picks prototypes by their names.
/// </remarks>
internal static class DotNetTemplate
{
    /// <summary>Where the templates are, from the repository's root.</summary>
    public const string Folder = "templates/dotnet-applications";

    /// <summary>The application's discovery macro.</summary>
    public const string App = "{#DOTNET.APP}";

    /// <summary>The runtime's discovery macro.</summary>
    public const string Runtime = "{#DOTNET.RUNTIME}";

    /// <summary>The dashboard's name.</summary>
    public const string DashboardName = ".NET applications";

    /// <summary>The guide the description points to.</summary>
    public const string Guide = "https://github.com/schroeder247/community-zabbix/blob/main/docs/guides/dotnet-applications.md";

    private const string ApplicationState = ".NET application state";
    private const string GcMode = ".NET GC mode";
    private const string HealthStatus = ".NET health status";

    /// <summary>The template's technical and visible name.</summary>
    public static string Name(ZabbixTemplateChecks checks) => checks == ZabbixTemplateChecks.Active ? ".NET applications by SDK agent active" : ".NET applications by SDK agent";

    /// <summary>The template's file name in <see cref="Folder"/>.</summary>
    public static string FileName(ZabbixTemplateChecks checks)
        => checks == ZabbixTemplateChecks.Active ? "template_dotnet_applications_sdk_agent_active.yaml" : "template_dotnet_applications_sdk_agent.yaml";

    /// <summary>The master of the dependent items: every measure, as JSON.</summary>
    public static string MetricsKey { get; } = Key(ZabbixDotNetKeys.Metrics);

    /// <summary>The master of the facts.</summary>
    public static string InfoKey { get; } = Key(ZabbixDotNetKeys.Info);

    /// <summary>Whether the application runs.</summary>
    public static string RunningKey { get; } = Key(ZabbixDotNetKeys.Running);

    /// <summary>The CPU time used, as a share of the processors, before the change per second makes it a rate.</summary>
    public const string CpuScript = """
        // The process's CPU time as a share of the processors it has, in %: the step after makes it a rate.
        var instruments = JSON.parse(value).instruments;
        var time = instruments['dotnet.process.cpu.time'], count = instruments['dotnet.process.cpu.count'];
        if (!time || !count || count.series.length !== 1 || !(count.series[0].value > 0)) {
            throw 'No CPU time or processor count this interval.';
        }
        var seconds = 0;
        for (var i = 0; i < time.series.length; i++) {
            if (typeof time.series[i].value !== 'number') {
                throw 'No CPU time this interval.';
            }
            seconds += time.series[i].value;
        }
        return seconds / count.series[0].value * 100;
        """;

    /// <summary>The seconds since the process started, from its start time in UTC.</summary>
    public const string UptimeScript = """
        // Seconds since the process started.
        var started = Date.parse(value);
        if (isNaN(started)) {
            throw 'Unreadable start time: ' + value;
        }
        return Math.max(0, Math.floor((Date.now() - started) / 1000));
        """;

    /// <summary>The template's macros, by name.</summary>
    public static IReadOnlyList<ZabbixTemplateMacro> Macros { get; } =
    [
        new("{$DOTNET.APP.DISCOVERY.INTERVAL}", "1m", "How often the agent is asked for its .NET applications."),
        new("{$DOTNET.APP.DOWN.TIME}", "5m", "How long an application must have been gone before it's reported as not running: a restarted application is found again at the next discovery."),
        new("{$DOTNET.APP.LOST.DELETE}", "7d", "How long the items of an application no longer discovered are kept. They're never disabled, so its \"not running\" problem stays visible until then."),
        new("{$DOTNET.APP.MATCHES}", ".*", "Discover the applications whose names match this regular expression."),
        new("{$DOTNET.APP.NOT_MATCHES}", "CHANGE_IF_NEEDED", "Leave out the applications whose names match this regular expression."),
        new("{$DOTNET.EXCEPTIONS.RATE.MIN}", "1", "Exceptions per second below which no spike is reported."),
        new("{$DOTNET.EXCEPTIONS.SPIKE}", "5", "How many times the last hour's average rate the last five minutes' must be to be a spike."),
        new("{$DOTNET.GC.HEAP.GROWTH.MIN}", "10", "By how many percent the GC heap's hourly low must have grown over six hours, each hour above the one before, to be reported."),
        new("{$DOTNET.GC.PAUSE.MAX}", "10", "The share of time paused by the GC, in percent, above which a problem is raised."),
        new("{$DOTNET.GC.PAUSE.TIME}", "5m", "How long the GC pause time must stay above its threshold."),
        new("{$DOTNET.INFO.INTERVAL}", "1m", "How often each application's facts and state are read."),
        new("{$DOTNET.METRICS.INTERVAL}", "10s", "How often each application's measures are read. Make it the agent's Meters.Interval, 10 seconds by default: a check between two intervals gives the last values again."),
        new("{$DOTNET.RESTART.UPTIME}", "10m", "An application whose uptime is below this has been restarted."),
        new("{$DOTNET.THREADPOOL.QUEUE.MAX}", "10", "The work items the thread pool's queue may hold at every check of the period before starvation is suspected."),
        new("{$DOTNET.THREADPOOL.QUEUE.TIME}", "5m", "The period over which the thread pool's queue is watched."),
    ];

    /// <summary>The item prototypes.</summary>
    public static IReadOnlyList<ZabbixTemplateItem> Items { get; } = BuildItems();

    /// <summary>The graph prototypes; none holds a runtime's variant, since a graph is made only when all its items are.</summary>
    public static IReadOnlyList<ZabbixTemplateGraph> Graphs { get; } =
    [
        new("graph:memory", App + ": Memory",
            [(Key("dotnet.process.memory.working_set"), "199C0D", false), (Key("dotnet.gc.last_collection.heap.size"), "F63100", false), (Key("dotnet.gc.last_collection.memory.committed_size"), "2774A4", false)]),
        new("graph:gc.collections", App + ": GC collections per second",
            [(Key("dotnet.gc.collections.rate", "gen0"), "199C0D", false), (Key("dotnet.gc.collections.rate", "gen1"), "F63100", false), (Key("dotnet.gc.collections.rate", "gen2"), "2774A4", false)]),
        new("graph:gc.allocation", App + ": GC allocation rate", [(Key("dotnet.gc.heap.total_allocated.rate"), "A54F10", false)]),
        new("graph:threadpool", App + ": Thread pool",
            [(Key("dotnet.thread_pool.thread.count"), "199C0D", false), (Key("dotnet.thread_pool.queue.length"), "F63100", false), (Key("dotnet.thread_pool.work_item.count.rate"), "2774A4", true)]),
        new("graph:exceptions", App + ": Exceptions and lock contentions",
            [(Key("dotnet.exceptions.rate"), "F63100", false), (Key("dotnet.monitor.lock_contentions.rate"), "2774A4", false)]),
        new("graph:jit", App + ": JIT", [(Key("dotnet.jit.compiled_methods.rate"), "199C0D", false), (Key("dotnet.jit.compilation.time.pct"), "F63100", true)]),
    ];

    /// <summary>
    /// The overrides: before .NET 9 the CPU from <c>cpu-usage</c>, before .NET 8 the GC pause time from <c>time-in-gc</c>,
    /// and no "not running" problem for a second instance, which a process id names and which never comes back.
    /// </summary>
    public static IReadOnlyList<ZabbixTemplateOverride> Overrides { get; } =
    [
        new("Before .NET 9: CPU from the cpu-usage counter", Runtime, @"^[678]\.",
        [
            ("ITEM_PROTOTYPE", ": CPU utilization$", false),
            ("ITEM_PROTOTYPE", @": CPU utilization \(cpu-usage counter\)$", true),
        ]),
        new("Before .NET 8: GC pause time from the time-in-gc counter", Runtime, @"^[67]\.",
        [
            ("ITEM_PROTOTYPE", ": GC pause time$", false),
            ("ITEM_PROTOTYPE", @": GC pause time \(time-in-gc counter\)$", true),
            ("TRIGGER_PROTOTYPE", ": High GC pause time$", false),
            ("TRIGGER_PROTOTYPE", @": High GC pause time \(time-in-gc counter\)$", true),
        ]),
        // Zabbix reads a pattern that starts with "@" as a global regular expression's name (7.0, "Regular expressions").
        new("A second instance: no not-running problem", App, @"^.+@[0-9]+(\.[0-9]+)?$",
        [
            ("TRIGGER_PROTOTYPE", ": Is not running$", false),
        ]),
    ];

    /// <summary>The Overview page's graphs: a line per application, by item name, so both variants of a measure meet.</summary>
    public static IReadOnlyList<(string Name, string Pattern)> OverviewGraphs { get; } =
    [
        ("CPU utilization", "*: CPU utilization*"),
        ("Working set", "*: Working set"),
        ("GC heap size", "*: GC heap size"),
        ("GC pause time", "*: GC pause time*"),
        ("Thread pool queue length", "*: Thread pool queue length"),
        ("Exceptions per second", "*: Exceptions per second"),
    ];

    /// <summary>A key of the application: <c>name[{#DOTNET.APP},…]</c>.</summary>
    public static string Key(string name, params string[] parameters) => $"{name}[{string.Join(',', [App, .. parameters])}]";

    /// <summary>The file of <paramref name="checks"/>: what its uuids are made from.</summary>
    public static ZabbixTemplateFile File(ZabbixTemplateChecks checks) => new("dotnet-applications", checks, Name(checks));

    /// <summary>The uuid of an entity of the template: see <see cref="ZabbixTemplateFile.Uuid"/>.</summary>
    public static string Uuid(ZabbixTemplateChecks checks, string id) => File(checks).Uuid(id);

    /// <summary>The discovery rule: the applications, each with every prototype.</summary>
    public static ZabbixTemplateRule Rule { get; } = new("rule:applications", ".NET applications discovery", ZabbixDotNetKeys.Discovery)
    {
        Delay = "{$DOTNET.APP.DISCOVERY.INTERVAL}",
        Filter = [new(App, "{$DOTNET.APP.MATCHES}"), new(App, "{$DOTNET.APP.NOT_MATCHES}", NotMatches: true)],
        Lifetime = "{$DOTNET.APP.LOST.DELETE}",
        EnabledLifetimeType = "DISABLE_NEVER",
        Description = "The .NET applications the agent finds on its host, its own process included: {#DOTNET.APP} names each, {#DOTNET.PID} is its process and {#DOTNET.RUNTIME} its runtime's version.",
        NamePrefix = App + ": ",
        Tags = [("application", App)],
        Items = Items,
        Graphs = Graphs,
        Overrides = Overrides,
    };

    /// <summary>
    /// The health of the application the agent runs in (docs/adr/0024-health-reports-and-telemetry.md, §1): the overall status
    /// its agent's <c>AddHealthReports()</c> answers from the last report, a key with no parameter, so its trigger needs no
    /// discovery. An agent built without the verb answers it "not supported".
    /// </summary>
    public static ZabbixTemplateItem HealthItem { get; } = new("item:health.status", ".NET health: overall status", ZabbixHealthReportPublisher.StatusKey)
    {
        Kind = ZabbixTemplateItemKind.Agent,
        Description = "The overall status of the health checks of the application the agent runs in, from its last health report: 0 unhealthy, 1 degraded, 2 healthy. The agent answers it when it's built with AddHealthReports(); before the first report the item is not supported.",
        Component = "health",
        ValueMap = HealthStatus,
        Triggers =
        [
            new("trigger:health.status", ".NET health: the application is not healthy", "last(/T/" + ZabbixHealthReportPublisher.StatusKey + ")<2", "WARNING", "availability")
            {
                OperationalData = "Status: {ITEM.LASTVALUE1}",
                Description = "The application's last health report is degraded or unhealthy. The per-check items of the health checks discovery say which check.",
            },
        ],
    };

    /// <summary>
    /// The application's health checks, one row each from <c>dotnet.health.discovery</c>, with each check's status and duration
    /// from the same last report.
    /// </summary>
    public static ZabbixTemplateRule HealthRule { get; } = new("rule:health", ".NET health checks discovery", ZabbixHealthReportPublisher.DiscoveryKey)
    {
        Delay = "1h",
        Description = "The health checks of the application the agent runs in, as its last health report names them: {#NAME} names each and {#TAGS} lists its tags.",
        NamePrefix = ".NET health check {#NAME}: ",
        Tags = [("health_check", "{#NAME}")],
        Items =
        [
            new("item:health.check.status", "status", ZabbixHealthReportPublisher.StatusKey + "[{#NAME}]")
            {
                Kind = ZabbixTemplateItemKind.Agent,
                Description = "The check's status in the last health report: 0 unhealthy, 1 degraded, 2 healthy.",
                Component = "health",
                ValueMap = HealthStatus,
            },
            new("item:health.check.duration", "duration", ZabbixHealthReportPublisher.DurationKey + "[{#NAME}]")
            {
                Kind = ZabbixTemplateItemKind.Agent,
                ValueType = "FLOAT",
                Units = "s",
                Description = "How long the check took in the last health report.",
                Component = "health",
            },
        ],
    };

    /// <summary>The template's YAML, as the committed file holds it.</summary>
    /// <param name="checks">Passive or active.</param>
    /// <param name="version">The SDK's version, for the vendor.</param>
    /// <param name="notice">The trademark notice, which ends the description.</param>
    /// <returns>The file's text.</returns>
    public static string Yaml(ZabbixTemplateChecks checks, string version, string notice)
        => ZabbixTemplateYaml.Write(ZabbixTemplateWriter.Comments(Name(checks), "DotNetTemplate.cs"), Document(checks, version, notice));

    /// <summary>Whether a prototype named <paramref name="name"/> of the kind <paramref name="kind"/> is discovered for a row.</summary>
    /// <param name="kind"><c>ITEM_PROTOTYPE</c> or <c>TRIGGER_PROTOTYPE</c>.</param>
    /// <param name="name">The prototype's name, the application's macro left in.</param>
    /// <param name="discovered">Whether the prototype is discovered by default.</param>
    /// <param name="application">The row's application.</param>
    /// <param name="runtime">The row's runtime version.</param>
    /// <returns>Whether the row gets it, after every override, as Zabbix applies them in order (<c>lld.c</c>, <c>lld_override_item</c>).</returns>
    public static bool Discovers(string kind, string name, bool discovered, string application, string runtime)
    {
        string resolved = name.Replace(App, application, StringComparison.Ordinal);
        foreach (ZabbixTemplateOverride over in Overrides)
        {
            string value = over.Macro == App ? application : runtime;
            if (!System.Text.RegularExpressions.Regex.IsMatch(value, over.Pattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant)) continue;
            foreach ((string target, string pattern, bool discover) in over.Operations)
                if (target == kind && System.Text.RegularExpressions.Regex.IsMatch(resolved, pattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant)) discovered = discover;
        }
        return discovered;
    }

    private static string Key(string name) => Key(name, []);

    private static string Mapped(string counter) => ZabbixDotNetCounterMap.Rows[counter].Instrument;

    private static List<ZabbixTemplateItem> BuildItems()
    {
        string generation = ZabbixDotNetCounterMap.GenerationTag;
        string collections = ZabbixDotNetCounterMap.CollectionsInstrument;
        string cpuTime = ZabbixMeterNaming.DocumentedOrders.Keys.Single(name => name == "dotnet.process.cpu.time");
        string heapSize = Mapped("gen-0-size");
        ZabbixTemplateItem Collections(string gen) => new($"item:gc.collections.{gen}", $"GC collections per second, {gen}", Key("dotnet.gc.collections.rate", gen))
        {
            ValueType = "FLOAT",
            Description = $"Garbage collections per second whose highest generation was {gen}, from {collections}.",
            Component = "garbage-collector",
            Master = MetricsKey,
            Path = new DotNetTemplateMetric(collections, DotNetTemplateSeries.Tagged, generation, gen),
            Steps = [ZabbixTemplateStep.ChangePerSecond],
        };
        return
        [
            new("item:metrics", "Get metrics", MetricsKey)
            {
                Kind = ZabbixTemplateItemKind.Agent,
                Delay = "{$DOTNET.METRICS.INTERVAL}",
                History = "0",
                ValueType = "TEXT",
                Description = "Every measure the agent collects for the application, as JSON: the master of the dependent items. It keeps no history.",
                Component = "raw",
            },
            new("item:info", "Get information", InfoKey)
            {
                Kind = ZabbixTemplateItemKind.Agent,
                Delay = "{$DOTNET.INFO.INTERVAL}",
                History = "0",
                ValueType = "TEXT",
                Description = "The application's process, runtime and session, as JSON: the master of the facts. It keeps no history.",
                Component = "raw",
            },
            new("item:running", "State", RunningKey)
            {
                Kind = ZabbixTemplateItemKind.Agent,
                Delay = "{$DOTNET.INFO.INTERVAL}",
                Description = "1 while the application runs, 0 once it has exited or when the agent knows none of its name.",
                Component = "availability",
                ValueMap = ApplicationState,
                Triggers =
                [
                    new("trigger:not-running", App + ": Is not running", "max(/T/" + RunningKey + ",{$DOTNET.APP.DOWN.TIME:\"" + App + "\"})=0", "HIGH", "availability")
                    {
                        EventName = App + ": Is not running for {$DOTNET.APP.DOWN.TIME:\"" + App + "\"}",
                        Description = "The agent has said for the whole period that the application exited, or that it knows none of its name. A restarted application is found again at the next discovery, within the period.",
                        ManualClose = true,
                    },
                ],
            },
            new("item:cpu", "CPU utilization", Key("dotnet.process.cpu.time.pct"))
            {
                ValueType = "FLOAT",
                Units = "%",
                Description = $"The CPU time the process used as a share of the processors it has, from {cpuTime} and {ZabbixDotNetCounterMap.ProcessorCountInstrument} (.NET 9 and later).",
                Component = "cpu",
                Master = MetricsKey,
                Steps = [ZabbixTemplateStep.JavaScript(CpuScript), ZabbixTemplateStep.ChangePerSecond],
                FirstMajor = 9,
            },
            new("item:cpu.cpu-usage", "CPU utilization (cpu-usage counter)", Key("dotnet.process.cpu.time.pct", "cpu-usage"))
            {
                ValueType = "FLOAT",
                Units = "%",
                Description = "The runtime's cpu-usage counter: the process's share of every processor over the last interval (before .NET 9).",
                Component = "cpu",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric("cpu-usage"),
                Discovered = false,
                LastMajor = 8,
            },
            new("item:memory.working_set", "Working set", Key(Mapped("working-set")))
            {
                Units = "B",
                Description = "The physical memory mapped to the process.",
                Component = "memory",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("working-set")),
            },
            new("item:gc.heap.size", "GC heap size", Key(heapSize))
            {
                Units = "B",
                Description = "The managed heap's size after the latest garbage collection, fragmentation included, every generation summed.",
                Component = "memory",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(heapSize, DotNetTemplateSeries.Sum),
            },
            new("item:gc.heap.size.low", "GC heap size, hourly low", Key(heapSize + ".low"))
            {
                Kind = ZabbixTemplateItemKind.Calculated,
                Delay = "1h",
                Formula = $"min(//{Key(heapSize)},1h)",
                Units = "B",
                Description = "The GC heap size's lowest value of the last hour: what the heap keeps after collections.",
                Component = "memory",
                Triggers =
                [
                    new("trigger:gc.heap.growth", App + ": GC heap has grown for 6 hours",
                        "monoinc(/T/" + Key(heapSize + ".low") + ",#6,\"strict\")=1 and last(/T/" + Key(heapSize + ".low") + ")>last(/T/" + Key(heapSize + ".low") + ",#6)*(1+{$DOTNET.GC.HEAP.GROWTH.MIN:\"" + App + "\"}/100)",
                        "WARNING", "capacity")
                    {
                        EventName = App + ": GC heap's hourly low has risen for 6 hours, by more than {$DOTNET.GC.HEAP.GROWTH.MIN:\"" + App + "\"}%",
                        Description = "Six hourly lows of the heap after collection, each above the one before: memory that only grows, as a leak does. Compare two dumps of the process to see what holds it.",
                        ManualClose = true,
                    },
                ],
            },
            new("item:gc.committed", "GC committed memory", Key(Mapped("gc-committed")))
            {
                Units = "B",
                Description = "The virtual memory the GC has committed, as of the latest garbage collection.",
                Component = "memory",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("gc-committed")),
            },
            new("item:gc.allocated", "GC allocation rate", Key(Mapped("alloc-rate") + ".rate"))
            {
                ValueType = "FLOAT",
                Units = "Bps",
                Description = "Bytes allocated on the managed heap per second.",
                Component = "memory",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("alloc-rate")),
                Steps = [ZabbixTemplateStep.ChangePerSecond],
            },
            Collections("gen0"),
            Collections("gen1"),
            Collections("gen2"),
            new("item:gc.pause", "GC pause time", Key(Mapped("total-pause-time-by-gc") + ".pct"))
            {
                ValueType = "FLOAT",
                Units = "%",
                Description = "The share of time the process was paused by the GC (.NET 8 and later).",
                Component = "garbage-collector",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("total-pause-time-by-gc")),
                Steps = [ZabbixTemplateStep.ChangePerSecond, ZabbixTemplateStep.Multiplier("100")],
                FirstMajor = 8,
                Triggers =
                [
                    new("trigger:gc.pause", App + ": High GC pause time", PauseExpression(Key(Mapped("total-pause-time-by-gc") + ".pct")), "WARNING", "performance")
                    {
                        EventName = PauseEventName,
                        OperationalData = "Paused: {ITEM.LASTVALUE1}",
                        Description = PauseDescription,
                    },
                ],
            },
            new("item:gc.pause.time-in-gc", "GC pause time (time-in-gc counter)", Key(Mapped("total-pause-time-by-gc") + ".pct", "time-in-gc"))
            {
                ValueType = "FLOAT",
                Units = "%",
                Description = "The runtime's time-in-gc counter: the share of time the latest garbage collection took since the one before (before .NET 8).",
                Component = "garbage-collector",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric("time-in-gc"),
                Discovered = false,
                LastMajor = 7,
                Triggers =
                [
                    new("trigger:gc.pause.time-in-gc", App + ": High GC pause time (time-in-gc counter)", PauseExpression(Key(Mapped("total-pause-time-by-gc") + ".pct", "time-in-gc")), "WARNING", "performance")
                    {
                        EventName = PauseEventName,
                        OperationalData = "Paused: {ITEM.LASTVALUE1}",
                        Description = PauseDescription,
                        Discovered = false,
                    },
                ],
            },
            new("item:threadpool.threads", "Thread pool threads", Key(Mapped("threadpool-thread-count")))
            {
                Description = "The thread pool's threads.",
                Component = "thread-pool",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("threadpool-thread-count")),
            },
            new("item:threadpool.queue", "Thread pool queue length", Key(Mapped("threadpool-queue-length")))
            {
                Description = "The work items queued for the thread pool.",
                Component = "thread-pool",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("threadpool-queue-length")),
                Triggers =
                [
                    new("trigger:threadpool.starvation", App + ": Thread pool starvation suspected",
                        "min(/T/" + Key(Mapped("threadpool-queue-length")) + ",{$DOTNET.THREADPOOL.QUEUE.TIME:\"" + App + "\"})>{$DOTNET.THREADPOOL.QUEUE.MAX:\"" + App + "\"}",
                        "WARNING", "performance")
                    {
                        EventName = App + ": Thread pool queue above {$DOTNET.THREADPOOL.QUEUE.MAX:\"" + App + "\"} for {$DOTNET.THREADPOOL.QUEUE.TIME:\"" + App + "\"}",
                        OperationalData = "Queue: {ITEM.LASTVALUE1}",
                        Description = "Work items waited in the thread pool's queue at every check of the period: the pool doesn't keep up. Blocking calls on its threads (sync over async) starve it; a thread count that climbs while the CPU stays well below 100% is the other sign.",
                    },
                ],
            },
            new("item:threadpool.completed", "Thread pool work items per second", Key(Mapped("threadpool-completed-items-count") + ".rate"))
            {
                ValueType = "FLOAT",
                Description = "Work items the thread pool completed per second.",
                Component = "thread-pool",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("threadpool-completed-items-count")),
                Steps = [ZabbixTemplateStep.ChangePerSecond],
            },
            new("item:locks.contentions", "Lock contentions per second", Key(Mapped("monitor-lock-contention-count") + ".rate"))
            {
                ValueType = "FLOAT",
                Description = "Times per second a thread had to wait for a monitor lock another held.",
                Component = "locks",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("monitor-lock-contention-count")),
                Steps = [ZabbixTemplateStep.ChangePerSecond],
            },
            new("item:exceptions", "Exceptions per second", Key(Mapped("exception-count") + ".rate"))
            {
                ValueType = "FLOAT",
                Description = "Exceptions thrown per second, every type summed.",
                Component = "exceptions",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("exception-count"), DotNetTemplateSeries.Sum),
                Steps = [ZabbixTemplateStep.ChangePerSecond],
                Triggers =
                [
                    new("trigger:exceptions.spike", App + ": Exception spike",
                        "avg(/T/" + Key(Mapped("exception-count") + ".rate") + ",5m)>{$DOTNET.EXCEPTIONS.RATE.MIN:\"" + App + "\"} and avg(/T/" + Key(Mapped("exception-count") + ".rate") + ",5m)>{$DOTNET.EXCEPTIONS.SPIKE:\"" + App + "\"}*avg(/T/" + Key(Mapped("exception-count") + ".rate") + ",1h)",
                        "WARNING", "notice")
                    {
                        EventName = App + ": Exceptions in the last 5 minutes above {$DOTNET.EXCEPTIONS.SPIKE:\"" + App + "\"} times the last hour's average",
                        OperationalData = "Exceptions per second: {ITEM.LASTVALUE1}",
                        Description = "The last five minutes' exception rate is above its floor and several times the last hour's average, the five minutes included: a steady rate never fires.",
                    },
                ],
            },
            new("item:jit.methods", "JIT methods compiled per second", Key(Mapped("methods-jitted-count") + ".rate"))
            {
                ValueType = "FLOAT",
                Description = "Methods the JIT compiler compiled per second: after the start, a steady rate means code generated at run time.",
                Component = "jit",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("methods-jitted-count")),
                Steps = [ZabbixTemplateStep.ChangePerSecond],
            },
            new("item:jit.time", "JIT compilation time", Key(Mapped("time-in-jit") + ".pct"))
            {
                ValueType = "FLOAT",
                Units = "%",
                Description = "The share of time the JIT compiler spent compiling, its threads summed.",
                Component = "jit",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("time-in-jit")),
                Steps = [ZabbixTemplateStep.ChangePerSecond, ZabbixTemplateStep.Multiplier("100")],
            },
            new("item:assemblies", "Assemblies loaded", Key(Mapped("assembly-count")))
            {
                Description = "The assemblies loaded in the process.",
                Component = "assemblies",
                Master = MetricsKey,
                Path = new DotNetTemplateMetric(Mapped("assembly-count")),
                Steps = [ZabbixTemplateStep.Heartbeat("1h")],
            },
            new("item:uptime", "Uptime", Key("dotnet.app.uptime"))
            {
                Units = "uptime",
                Description = "The time since the process started.",
                Component = "runtime",
                Master = InfoKey,
                Steps = [ZabbixTemplateStep.JsonPath("$.startTime"), ZabbixTemplateStep.JavaScript(UptimeScript)],
                Triggers =
                [
                    new("trigger:restarted", App + ": Has been restarted", "last(/T/" + Key("dotnet.app.uptime") + ")<{$DOTNET.RESTART.UPTIME:\"" + App + "\"}", "INFO", "notice")
                    {
                        EventName = App + ": Has been restarted (uptime < {$DOTNET.RESTART.UPTIME:\"" + App + "\"})",
                        Description = "The application's process started less than the threshold ago.",
                        ManualClose = true,
                    },
                ],
            },
            new("item:runtime", ".NET version", Key("dotnet.app.runtime"))
            {
                ValueType = "CHAR",
                Description = "The version of the runtime the process runs on.",
                Component = "runtime",
                Master = InfoKey,
                Steps = [ZabbixTemplateStep.JsonPath("$.runtime"), ZabbixTemplateStep.Heartbeat("1d")],
            },
            new("item:gc.server", "GC mode", Key("dotnet.app.gc.server"))
            {
                Description = "Whether the process runs the server GC or the workstation GC, as its configuration asks.",
                Component = "garbage-collector",
                ValueMap = GcMode,
                Master = InfoKey,
                Steps = [ZabbixTemplateStep.JsonPath("$.gc.server"), ZabbixTemplateStep.BoolToDecimal, ZabbixTemplateStep.Heartbeat("1d")],
            },
            new("item:metrics.state", "Metrics collection state", Key("dotnet.app.metrics.state"))
            {
                ValueType = "CHAR",
                Description = "How the agent reads the application's measures: collecting, starting, reconnecting, shared (another tool's session sets the pace) or idle.",
                Component = "runtime",
                Master = InfoKey,
                Steps = [ZabbixTemplateStep.JsonPath("$.metrics.state"), ZabbixTemplateStep.Heartbeat("1h")],
            },
        ];
    }

    private const string PauseEventName = App + ": GC pause time above {$DOTNET.GC.PAUSE.MAX:\"" + App + "\"}% for {$DOTNET.GC.PAUSE.TIME:\"" + App + "\"}";

    private const string PauseDescription = "The GC paused the process for more than the threshold's share of the time for the whole period: allocations outpace the heap, or the heap is near its limit.";

    private static string PauseExpression(string key)
        => "min(/T/" + key + ",{$DOTNET.GC.PAUSE.TIME:\"" + App + "\"})>{$DOTNET.GC.PAUSE.MAX:\"" + App + "\"}";

    private static YamlMap Document(ZabbixTemplateChecks checks, string version, string notice)
    {
        ZabbixTemplateFile file = File(checks);
        return ZabbixTemplateWriter.Document(new YamlMap
        {
            { "uuid", file.Uuid("template") },
            { "template", file.Name },
            { "name", file.Name },
            { "description", Description(notice) },
            { "vendor", ZabbixTemplateWriter.VendorOf(version) },
            { "groups", ZabbixTemplateWriter.Groups() },
            { "items", new object[] { ZabbixTemplateWriter.Item(file, HealthItem, string.Empty, [], prototype: false) } },
            { "discovery_rules", new object[] { ZabbixTemplateWriter.Rule(file, Rule), ZabbixTemplateWriter.Rule(file, HealthRule) } },
            { "tags", ZabbixTemplateWriter.Tags(("class", "software"), ("target", "dotnet")) },
            { "macros", ZabbixTemplateWriter.Macros(Macros) },
            { "dashboards", new object[] { Dashboard(file) } },
            { "valuemaps", new object[] { ZabbixTemplateWriter.ValueMap(file, ApplicationState, ("0", "Not running"), ("1", "Running")), ZabbixTemplateWriter.ValueMap(file, GcMode, ("0", "Workstation"), ("1", "Server")), ZabbixTemplateWriter.ValueMap(file, HealthStatus, ("0", "Unhealthy"), ("1", "Degraded"), ("2", "Healthy")) } },
        });
    }

    private static string Description(string notice) => string.Join('\n',
        "The .NET applications on a host, discovered and read by an agent built with the Community Zabbix SDK",
        "(Community.Zabbix.Agent.DotNet, AddDotNetApplications): CPU and memory, the GC, the thread pool, lock contentions,",
        "exceptions, JIT and assemblies, with no code in the applications. Zabbix's own agents don't answer these keys.",
        string.Empty,
        "Make {$DOTNET.METRICS.INTERVAL} the agent's Meters.Interval, 10 seconds by default. Before .NET 9 the CPU comes from the",
        "runtime's cpu-usage counter, and before .NET 8 the GC pause time from time-in-gc. An application that goes keeps its items",
        "until {$DOTNET.APP.LOST.DELETE} has passed, so its \"not running\" problem stays visible.",
        string.Empty,
        "The dotnet.health items read the health checks of the application the agent runs in, when it's built with AddHealthReports().",
        string.Empty,
        "Guide: " + Guide,
        string.Empty,
        notice);

    // One dashboard of two pages: the Overview's graphs have a line per application, by item name; on the Applications page each
    // widget is a graph prototype's grid of one column, sorted by name, so a row of widgets is one application's.
    private static YamlMap Dashboard(ZabbixTemplateFile file)
    {
        Func<string> reference = ZabbixTemplateWriter.References();
        List<(int X, int Y, YamlMap Widget)> overview = [(0, 0, ZabbixTemplateWriter.Widget("problems", null, 0, 0, 72, 4, [ZabbixTemplateWriter.Field("STRING", "reference", reference())]))];
        for (int i = 0; i < OverviewGraphs.Count; i++)
        {
            (string title, string pattern) = OverviewGraphs[i];
            (int x, int y) = ((i % 3) * 24, 4 + ((i / 3) * 5));
            overview.Add((x, y, ZabbixTemplateWriter.Widget("svggraph", title, x, y, 24, 5,
                [ZabbixTemplateWriter.Field("STRING", "ds.0.color", "FF465C"), ZabbixTemplateWriter.Field("STRING", "ds.0.items.0", pattern), ZabbixTemplateWriter.Field("STRING", "reference", reference())])));
        }
        List<(int X, int Y, YamlMap Widget)> applications = [];
        for (int i = 0; i < Graphs.Count; i++)
        {
            (int x, int y) = ((i % 3) * 24, (i / 3) * 12);
            applications.Add((x, y, ZabbixTemplateWriter.Widget("graphprototype", null, x, y, 24, 12,
            [
                ZabbixTemplateWriter.Field("INTEGER", "columns", "1"),
                ZabbixTemplateWriter.GraphPrototypeField(file.Name, Graphs[i].Name),
                ZabbixTemplateWriter.Field("STRING", "reference", reference()),
                ZabbixTemplateWriter.Field("INTEGER", "rows", "3"),
            ])));
        }
        return new YamlMap
        {
            { "uuid", file.Uuid("dashboard:applications") },
            { "name", DashboardName },
            {
                "pages", new object[]
                {
                    new YamlMap { { "name", "Overview" }, { "widgets", ZabbixTemplateWriter.Ordered(overview) } },
                    new YamlMap { { "name", "Applications" }, { "widgets", ZabbixTemplateWriter.Ordered(applications) } },
                }
            },
        };
    }

    /// <summary>The key with its application parameter given: what a discovered item's key is.</summary>
    /// <param name="key">A prototype's key.</param>
    /// <param name="application">The application's name.</param>
    /// <returns>The discovered key.</returns>
    public static string Discovered(string key, string application) => key.Replace(App, application, StringComparison.Ordinal);

    /// <summary>The prototypes a row of <paramref name="runtime"/> gets, by key.</summary>
    /// <param name="application">The row's application.</param>
    /// <param name="runtime">The row's runtime version.</param>
    /// <returns>The item prototypes.</returns>
    public static IReadOnlyList<ZabbixTemplateItem> For(string application, string runtime)
        => [.. Items.Where(item => Discovers("ITEM_PROTOTYPE", App + ": " + item.Name, item.Discovered, application, runtime))];

    /// <summary>A runtime version's major.</summary>
    public static int Major(string runtime) => int.Parse(runtime.AsSpan(0, runtime.IndexOf('.', StringComparison.Ordinal)), NumberStyles.None, CultureInfo.InvariantCulture);
}
