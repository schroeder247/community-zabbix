// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Community.Zabbix.DotNet;
using Community.Zabbix.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>Whether a template's agent items are passive checks or active ones.</summary>
internal enum DotNetTemplateChecks
{
    /// <summary>Zabbix agent: the server polls the agent.</summary>
    Passive,

    /// <summary>Zabbix agent (active): the agent asks for its checks and sends their values.</summary>
    Active,
}

/// <summary>How an item prototype gets its value.</summary>
internal enum DotNetTemplateItemKind
{
    /// <summary>An agent check of the template's type, on one of the package's keys.</summary>
    Agent,

    /// <summary>A dependent item of a master on the package's keys.</summary>
    Dependent,

    /// <summary>A calculated item over another prototype's history.</summary>
    Calculated,
}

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
internal sealed record DotNetTemplateMetric(string Instrument, DotNetTemplateSeries Series = DotNetTemplateSeries.First, string? Tag = null, string? TagValue = null)
{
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

/// <summary>One preprocessing step, as the export names it.</summary>
/// <param name="Type">The step's type: <c>JSONPATH</c>, <c>CHANGE_PER_SECOND</c>, …</param>
/// <param name="Parameters">Its parameters; a step without any exports one empty parameter, as Zabbix's export does.</param>
/// <param name="ErrorHandler">"Custom on fail", when the step has one.</param>
internal sealed record DotNetTemplateStep(string Type, IReadOnlyList<string> Parameters, string? ErrorHandler = null)
{
    /// <summary>A JSONPath whose failure discards the value, so the item keeps its last one.</summary>
    public static DotNetTemplateStep JsonPath(string path) => new("JSONPATH", [path], "DISCARD_VALUE");

    /// <summary>A script whose failure discards the value.</summary>
    public static DotNetTemplateStep JavaScript(string code) => new("JAVASCRIPT", [code], "DISCARD_VALUE");

    /// <summary>Change per second: a running total as a rate; a decrease is discarded.</summary>
    public static DotNetTemplateStep ChangePerSecond { get; } = new("CHANGE_PER_SECOND", [string.Empty]);

    /// <summary>Boolean to decimal.</summary>
    public static DotNetTemplateStep BoolToDecimal { get; } = new("BOOL_TO_DECIMAL", [string.Empty]);

    /// <summary>A custom multiplier.</summary>
    public static DotNetTemplateStep Multiplier(string factor) => new("MULTIPLIER", [factor]);

    /// <summary>Discard unchanged with heartbeat.</summary>
    public static DotNetTemplateStep Heartbeat(string period) => new("DISCARD_UNCHANGED_HEARTBEAT", [period]);
}

/// <summary>A trigger prototype of one item; its expression names the template as <c>/T/</c>.</summary>
/// <param name="Id">Its stable id, which its uuid is made from.</param>
/// <param name="Name">Its name after <c>{#DOTNET.APP}: </c>.</param>
/// <param name="Expression">Its expression, the template's name written <c>/T/</c>.</param>
/// <param name="Priority">Its severity, as the export names it.</param>
/// <param name="Scope">Its <c>scope</c> tag.</param>
internal sealed record DotNetTemplateTrigger(string Id, string Name, string Expression, string Priority, string Scope)
{
    /// <summary>The event name, with the thresholds.</summary>
    public string? EventName { get; init; }

    /// <summary>The operational data.</summary>
    public string? OperationalData { get; init; }

    /// <summary>What it means and what to look at.</summary>
    public required string Description { get; init; }

    /// <summary>Whether a problem can be closed by hand.</summary>
    public bool ManualClose { get; init; }

    /// <summary>Whether it's discovered unless an override says otherwise.</summary>
    public bool Discovered { get; init; } = true;

    /// <summary>The expression for the template <paramref name="template"/>.</summary>
    public string ExpressionFor(string template) => Expression.Replace("/T/", "/" + template + "/", StringComparison.Ordinal);
}

/// <summary>An item prototype: its key, how it gets its value, its type, and the runtimes it's meant for.</summary>
/// <param name="Id">Its stable id, which its uuid is made from: a renamed key keeps its uuid, and so its history.</param>
/// <param name="Name">Its name after <c>{#DOTNET.APP}: </c>.</param>
/// <param name="Key">Its key.</param>
internal sealed record DotNetTemplateItem(string Id, string Name, string Key)
{
    /// <summary>How it gets its value.</summary>
    public DotNetTemplateItemKind Kind { get; init; } = DotNetTemplateItemKind.Dependent;

    /// <summary>A dependent item's master key.</summary>
    public string? Master { get; init; }

    /// <summary>An agent or calculated item's update interval.</summary>
    public string? Delay { get; init; }

    /// <summary>A calculated item's formula.</summary>
    public string? Formula { get; init; }

    /// <summary>Its type of information, as the export names it.</summary>
    public string ValueType { get; init; } = "UNSIGNED";

    /// <summary>Its history storage period, when not Zabbix's default.</summary>
    public string? History { get; init; }

    /// <summary>Its units.</summary>
    public string? Units { get; init; }

    /// <summary>What it measures.</summary>
    public required string Description { get; init; }

    /// <summary>Its <c>component</c> tag.</summary>
    public required string Component { get; init; }

    /// <summary>Its value map's name.</summary>
    public string? ValueMap { get; init; }

    /// <summary>The value of <c>dotnet.app.metrics</c> a dependent item reads by a JSONPath.</summary>
    public DotNetTemplateMetric? Metric { get; init; }

    /// <summary>Its preprocessing: the JSONPath of <see cref="Metric"/>, if any, comes first.</summary>
    public IReadOnlyList<DotNetTemplateStep> Steps { get; init; } = [];

    /// <summary>Whether it's discovered unless an override says otherwise.</summary>
    public bool Discovered { get; init; } = true;

    /// <summary>The oldest runtime it's meant for, its major version.</summary>
    public int FirstMajor { get; init; } = 6;

    /// <summary>The newest runtime it's meant for.</summary>
    public int LastMajor { get; init; } = int.MaxValue;

    /// <summary>Its trigger prototypes.</summary>
    public IReadOnlyList<DotNetTemplateTrigger> Triggers { get; init; } = [];

    /// <summary>Every step, in order.</summary>
    public IEnumerable<DotNetTemplateStep> Preprocessing => Metric is { } metric ? Steps.Prepend(DotNetTemplateStep.JsonPath(metric.Text)) : Steps;
}

/// <summary>A graph prototype and its items, each a key and a colour, on the left axis unless said.</summary>
internal sealed record DotNetTemplateGraph(string Id, string Name, IReadOnlyList<(string Key, string Color, bool Right)> Items);

/// <summary>An override: a filter on one LLD macro, and operations that turn prototypes off or on by their names.</summary>
internal sealed record DotNetTemplateOverride(string Name, string Macro, string Pattern, IReadOnlyList<(string Object, string Pattern, bool Discover)> Operations);

/// <summary>A user macro of the template.</summary>
internal sealed record DotNetTemplateMacro(string Name, string Value, string Description);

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

    /// <summary>The template group of Zabbix's own application templates, with Zabbix's uuid, so an import finds it.</summary>
    public const string GroupName = "Templates/Applications";

    /// <summary>The group's uuid in every template Zabbix ships.</summary>
    public const string GroupUuid = "a571c0d144b14fd4a87a9d9b2aa9fcd6";

    /// <summary>The vendor the templates name.</summary>
    public const string Vendor = "Community.Zabbix";

    /// <summary>The dashboard's name.</summary>
    public const string DashboardName = ".NET applications";

    /// <summary>The guide the description points to.</summary>
    public const string Guide = "https://github.com/schroeder247/community-zabbix/blob/main/docs/guides/dotnet-applications.md";

    private const string ApplicationState = ".NET application state";
    private const string GcMode = ".NET GC mode";

    /// <summary>The template's technical and visible name.</summary>
    public static string Name(DotNetTemplateChecks checks) => checks == DotNetTemplateChecks.Active ? ".NET applications by SDK agent active" : ".NET applications by SDK agent";

    /// <summary>The template's file name in <see cref="Folder"/>.</summary>
    public static string FileName(DotNetTemplateChecks checks)
        => checks == DotNetTemplateChecks.Active ? "template_dotnet_applications_sdk_agent_active.yaml" : "template_dotnet_applications_sdk_agent.yaml";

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
    public static IReadOnlyList<DotNetTemplateMacro> Macros { get; } =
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
    public static IReadOnlyList<DotNetTemplateItem> Items { get; } = BuildItems();

    /// <summary>The graph prototypes; none holds a runtime's variant, since a graph is made only when all its items are.</summary>
    public static IReadOnlyList<DotNetTemplateGraph> Graphs { get; } =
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
    public static IReadOnlyList<DotNetTemplateOverride> Overrides { get; } =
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

    /// <summary>The SDK's version, which the templates' vendor names: Directory.Build.props' prefix and suffix.</summary>
    public static string SdkVersion()
    {
        XElement properties = XDocument.Load(Path.Combine(Repository.Root, "Directory.Build.props")).Root!;
        string prefix = properties.Descendants("VersionPrefix").Single().Value;
        string suffix = properties.Descendants("VersionSuffix").SingleOrDefault()?.Value ?? string.Empty;
        return suffix.Length == 0 ? prefix : prefix + "-" + suffix;
    }

    /// <summary>The trademark notice every shipped artefact ends with: Directory.Build.props' <c>ZabbixTrademarkNotice</c>.</summary>
    public static string Notice()
        => XDocument.Load(Path.Combine(Repository.Root, "Directory.Build.props")).Descendants("ZabbixTrademarkNotice").Single().Value;

    /// <summary>A key of the application: <c>name[{#DOTNET.APP},…]</c>.</summary>
    public static string Key(string name, params string[] parameters) => $"{name}[{string.Join(',', [App, .. parameters])}]";

    /// <summary>
    /// A uuid made from a stable id: the first 16 bytes of the id's SHA-256 with the version and variant bits of a UUIDv4, the
    /// form Zabbix's API requires (<c>CApiInputValidator::validateUuid</c>). The same id always makes the same uuid, so an
    /// import updates what it imported before, and the two templates never share one.
    /// </summary>
    /// <param name="checks">The template.</param>
    /// <param name="id">The entity's stable id.</param>
    /// <returns>32 lower-case hexadecimal digits.</returns>
    public static string Uuid(DotNetTemplateChecks checks, string id)
    {
        string template = checks == DotNetTemplateChecks.Active ? "active" : "passive";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"community-zabbix/dotnet-applications/{template}/{id}"));
        hash[6] = (byte)(0x40 | (hash[6] & 0x0F));
        hash[8] = (byte)(0x80 | (hash[8] & 0x3F));
        return Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }

    /// <summary>The template's YAML, as the committed file holds it.</summary>
    /// <param name="checks">Passive or active.</param>
    /// <param name="version">The SDK's version, for the vendor.</param>
    /// <param name="notice">The trademark notice, which ends the description.</param>
    /// <returns>The file's text.</returns>
    public static string Yaml(DotNetTemplateChecks checks, string version, string notice)
        => ZabbixTemplateYaml.Write(
            [
                "This Source Code Form is subject to the terms of the Mozilla Public",
                "License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0",
                string.Empty,
                $"{Name(checks)}: Zabbix's 7.0 export format, which 7.0, 7.4 and 8.0 import.",
                "Generated from tests/Zabbix.Tests/DotNetTemplate.cs by tools/regenerate-templates.sh: edit the generator, not this file.",
            ],
            Document(checks, version, notice));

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
        foreach (DotNetTemplateOverride over in Overrides)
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

    private static List<DotNetTemplateItem> BuildItems()
    {
        string generation = ZabbixDotNetCounterMap.GenerationTag;
        string collections = ZabbixDotNetCounterMap.CollectionsInstrument;
        string cpuTime = ZabbixMeterNaming.DocumentedOrders.Keys.Single(name => name == "dotnet.process.cpu.time");
        string heapSize = Mapped("gen-0-size");
        DotNetTemplateItem Collections(string gen) => new($"item:gc.collections.{gen}", $"GC collections per second, {gen}", Key("dotnet.gc.collections.rate", gen))
        {
            ValueType = "FLOAT",
            Description = $"Garbage collections per second whose highest generation was {gen}, from {collections}.",
            Component = "garbage-collector",
            Master = MetricsKey,
            Metric = new(collections, DotNetTemplateSeries.Tagged, generation, gen),
            Steps = [DotNetTemplateStep.ChangePerSecond],
        };
        return
        [
            new("item:metrics", "Get metrics", MetricsKey)
            {
                Kind = DotNetTemplateItemKind.Agent,
                Delay = "{$DOTNET.METRICS.INTERVAL}",
                History = "0",
                ValueType = "TEXT",
                Description = "Every measure the agent collects for the application, as JSON: the master of the dependent items. It keeps no history.",
                Component = "raw",
            },
            new("item:info", "Get information", InfoKey)
            {
                Kind = DotNetTemplateItemKind.Agent,
                Delay = "{$DOTNET.INFO.INTERVAL}",
                History = "0",
                ValueType = "TEXT",
                Description = "The application's process, runtime and session, as JSON: the master of the facts. It keeps no history.",
                Component = "raw",
            },
            new("item:running", "State", RunningKey)
            {
                Kind = DotNetTemplateItemKind.Agent,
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
                Steps = [DotNetTemplateStep.JavaScript(CpuScript), DotNetTemplateStep.ChangePerSecond],
                FirstMajor = 9,
            },
            new("item:cpu.cpu-usage", "CPU utilization (cpu-usage counter)", Key("dotnet.process.cpu.time.pct", "cpu-usage"))
            {
                ValueType = "FLOAT",
                Units = "%",
                Description = "The runtime's cpu-usage counter: the process's share of every processor over the last interval (before .NET 9).",
                Component = "cpu",
                Master = MetricsKey,
                Metric = new("cpu-usage"),
                Discovered = false,
                LastMajor = 8,
            },
            new("item:memory.working_set", "Working set", Key(Mapped("working-set")))
            {
                Units = "B",
                Description = "The physical memory mapped to the process.",
                Component = "memory",
                Master = MetricsKey,
                Metric = new(Mapped("working-set")),
            },
            new("item:gc.heap.size", "GC heap size", Key(heapSize))
            {
                Units = "B",
                Description = "The managed heap's size after the latest garbage collection, fragmentation included, every generation summed.",
                Component = "memory",
                Master = MetricsKey,
                Metric = new(heapSize, DotNetTemplateSeries.Sum),
            },
            new("item:gc.heap.size.low", "GC heap size, hourly low", Key(heapSize + ".low"))
            {
                Kind = DotNetTemplateItemKind.Calculated,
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
                Metric = new(Mapped("gc-committed")),
            },
            new("item:gc.allocated", "GC allocation rate", Key(Mapped("alloc-rate") + ".rate"))
            {
                ValueType = "FLOAT",
                Units = "Bps",
                Description = "Bytes allocated on the managed heap per second.",
                Component = "memory",
                Master = MetricsKey,
                Metric = new(Mapped("alloc-rate")),
                Steps = [DotNetTemplateStep.ChangePerSecond],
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
                Metric = new(Mapped("total-pause-time-by-gc")),
                Steps = [DotNetTemplateStep.ChangePerSecond, DotNetTemplateStep.Multiplier("100")],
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
                Metric = new("time-in-gc"),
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
                Metric = new(Mapped("threadpool-thread-count")),
            },
            new("item:threadpool.queue", "Thread pool queue length", Key(Mapped("threadpool-queue-length")))
            {
                Description = "The work items queued for the thread pool.",
                Component = "thread-pool",
                Master = MetricsKey,
                Metric = new(Mapped("threadpool-queue-length")),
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
                Metric = new(Mapped("threadpool-completed-items-count")),
                Steps = [DotNetTemplateStep.ChangePerSecond],
            },
            new("item:locks.contentions", "Lock contentions per second", Key(Mapped("monitor-lock-contention-count") + ".rate"))
            {
                ValueType = "FLOAT",
                Description = "Times per second a thread had to wait for a monitor lock another held.",
                Component = "locks",
                Master = MetricsKey,
                Metric = new(Mapped("monitor-lock-contention-count")),
                Steps = [DotNetTemplateStep.ChangePerSecond],
            },
            new("item:exceptions", "Exceptions per second", Key(Mapped("exception-count") + ".rate"))
            {
                ValueType = "FLOAT",
                Description = "Exceptions thrown per second, every type summed.",
                Component = "exceptions",
                Master = MetricsKey,
                Metric = new(Mapped("exception-count"), DotNetTemplateSeries.Sum),
                Steps = [DotNetTemplateStep.ChangePerSecond],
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
                Metric = new(Mapped("methods-jitted-count")),
                Steps = [DotNetTemplateStep.ChangePerSecond],
            },
            new("item:jit.time", "JIT compilation time", Key(Mapped("time-in-jit") + ".pct"))
            {
                ValueType = "FLOAT",
                Units = "%",
                Description = "The share of time the JIT compiler spent compiling, its threads summed.",
                Component = "jit",
                Master = MetricsKey,
                Metric = new(Mapped("time-in-jit")),
                Steps = [DotNetTemplateStep.ChangePerSecond, DotNetTemplateStep.Multiplier("100")],
            },
            new("item:assemblies", "Assemblies loaded", Key(Mapped("assembly-count")))
            {
                Description = "The assemblies loaded in the process.",
                Component = "assemblies",
                Master = MetricsKey,
                Metric = new(Mapped("assembly-count")),
                Steps = [DotNetTemplateStep.Heartbeat("1h")],
            },
            new("item:uptime", "Uptime", Key("dotnet.app.uptime"))
            {
                Units = "uptime",
                Description = "The time since the process started.",
                Component = "runtime",
                Master = InfoKey,
                Steps = [DotNetTemplateStep.JsonPath("$.startTime"), DotNetTemplateStep.JavaScript(UptimeScript)],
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
                Steps = [DotNetTemplateStep.JsonPath("$.runtime"), DotNetTemplateStep.Heartbeat("1d")],
            },
            new("item:gc.server", "GC mode", Key("dotnet.app.gc.server"))
            {
                Description = "Whether the process runs the server GC or the workstation GC, as its configuration asks.",
                Component = "garbage-collector",
                ValueMap = GcMode,
                Master = InfoKey,
                Steps = [DotNetTemplateStep.JsonPath("$.gc.server"), DotNetTemplateStep.BoolToDecimal, DotNetTemplateStep.Heartbeat("1d")],
            },
            new("item:metrics.state", "Metrics collection state", Key("dotnet.app.metrics.state"))
            {
                ValueType = "CHAR",
                Description = "How the agent reads the application's measures: collecting, starting, reconnecting, shared (another tool's session sets the pace) or idle.",
                Component = "runtime",
                Master = InfoKey,
                Steps = [DotNetTemplateStep.JsonPath("$.metrics.state"), DotNetTemplateStep.Heartbeat("1h")],
            },
        ];
    }

    private const string PauseEventName = App + ": GC pause time above {$DOTNET.GC.PAUSE.MAX:\"" + App + "\"}% for {$DOTNET.GC.PAUSE.TIME:\"" + App + "\"}";

    private const string PauseDescription = "The GC paused the process for more than the threshold's share of the time for the whole period: allocations outpace the heap, or the heap is near its limit.";

    private static string PauseExpression(string key)
        => "min(/T/" + key + ",{$DOTNET.GC.PAUSE.TIME:\"" + App + "\"})>{$DOTNET.GC.PAUSE.MAX:\"" + App + "\"}";

    private static YamlMap Document(DotNetTemplateChecks checks, string version, string notice)
    {
        string name = Name(checks);
        var template = new YamlMap
        {
            { "uuid", Uuid(checks, "template") },
            { "template", name },
            { "name", name },
            { "description", Description(notice) },
            { "vendor", new YamlMap { { "name", Vendor }, { "version", version } } },
            { "groups", new object[] { new YamlMap { { "name", GroupName } } } },
            { "discovery_rules", new object[] { Rule(checks, name) } },
            { "tags", Tags(("class", "software"), ("target", "dotnet")) },
            { "macros", Macros.OrderBy(macro => macro.Name, StringComparer.Ordinal).Select(macro => (object)new YamlMap { { "macro", macro.Name }, { "value", macro.Value }, { "description", macro.Description } }).ToArray() },
            { "dashboards", new object[] { Dashboard(checks, name) } },
            { "valuemaps", new object[] { ValueMap(checks, ApplicationState, ("0", "Not running"), ("1", "Running")), ValueMap(checks, GcMode, ("0", "Workstation"), ("1", "Server")) } },
        };
        return new YamlMap
        {
            {
                "zabbix_export", new YamlMap
                {
                    { "version", "7.0" },
                    { "template_groups", new object[] { new YamlMap { { "uuid", GroupUuid }, { "name", GroupName } } } },
                    { "templates", new object[] { template } },
                }
            },
        };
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
        "Guide: " + Guide,
        string.Empty,
        notice);

    private static YamlMap Rule(DotNetTemplateChecks checks, string template)
    {
        var rule = new YamlMap
        {
            { "uuid", Uuid(checks, "rule:applications") },
            { "name", ".NET applications discovery" },
            { "type", TypeOf(checks) },
            { "key", ZabbixDotNetKeys.Discovery },
            { "delay", "{$DOTNET.APP.DISCOVERY.INTERVAL}" },
            {
                "filter", new YamlMap
                {
                    { "evaltype", "AND" },
                    {
                        "conditions", new object[]
                        {
                            new YamlMap { { "macro", App }, { "value", "{$DOTNET.APP.MATCHES}" }, { "formulaid", "A" } },
                            new YamlMap { { "macro", App }, { "value", "{$DOTNET.APP.NOT_MATCHES}" }, { "operator", "NOT_MATCHES_REGEX" }, { "formulaid", "B" } },
                        }
                    },
                }
            },
            { "lifetime", "{$DOTNET.APP.LOST.DELETE}" },
            { "enabled_lifetime_type", "DISABLE_NEVER" },
            { "description", "The .NET applications the agent finds on its host, its own process included: {#DOTNET.APP} names each, {#DOTNET.PID} is its process and {#DOTNET.RUNTIME} its runtime's version." },
            { "item_prototypes", Items.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => (object)Item(checks, template, item)).ToArray() },
            { "graph_prototypes", Graphs.OrderBy(graph => graph.Name, StringComparer.Ordinal).Select(graph => (object)Graph(checks, template, graph)).ToArray() },
            { "overrides", Overrides.Select((over, index) => (object)Override(over, index + 1)).ToArray() },
        };
        return rule;
    }

    private static string? TypeOf(DotNetTemplateChecks checks) => checks == DotNetTemplateChecks.Active ? "ZABBIX_ACTIVE" : null;

    private static YamlMap Item(DotNetTemplateChecks checks, string template, DotNetTemplateItem item)
    {
        bool numeric = item.ValueType is "UNSIGNED" or "FLOAT";
        var map = new YamlMap
        {
            { "uuid", Uuid(checks, item.Id) },
            { "name", App + ": " + item.Name },
            {
                "type", item.Kind switch
                {
                    DotNetTemplateItemKind.Agent => TypeOf(checks),
                    DotNetTemplateItemKind.Calculated => "CALCULATED",
                    _ => "DEPENDENT",
                }
            },
            { "key", item.Key },
            { "delay", item.Kind == DotNetTemplateItemKind.Dependent ? "0" : item.Delay },
            { "history", item.History },
            { "value_type", item.ValueType == "UNSIGNED" ? null : item.ValueType },
            { "trends", numeric ? null : "0" },
            { "discover", item.Discovered ? null : "NO_DISCOVER" },
            { "units", item.Units },
            { "params", item.Formula },
            { "description", item.Description },
            { "valuemap", item.ValueMap is { } valueMap ? new YamlMap { { "name", valueMap } } : null },
            { "preprocessing", item.Preprocessing.Select(step => (object)Step(step)).ToArray() },
            { "master_item", item.Master is { } master ? new YamlMap { { "key", master } } : null },
            { "tags", Tags(("application", App), ("component", item.Component)) },
            { "trigger_prototypes", item.Triggers.Select(trigger => (object)Trigger(checks, template, trigger)).ToArray() },
        };
        return map;
    }

    private static YamlMap Step(DotNetTemplateStep step) => new()
    {
        { "type", step.Type },
        { "parameters", step.Parameters.Cast<object>().ToArray() },
        { "error_handler", step.ErrorHandler },
    };

    private static YamlMap Trigger(DotNetTemplateChecks checks, string template, DotNetTemplateTrigger trigger) => new()
    {
        { "uuid", Uuid(checks, trigger.Id) },
        { "expression", trigger.ExpressionFor(template) },
        { "name", trigger.Name },
        { "event_name", trigger.EventName },
        { "opdata", trigger.OperationalData },
        { "discover", trigger.Discovered ? null : "NO_DISCOVER" },
        { "priority", trigger.Priority },
        { "description", trigger.Description },
        { "manual_close", trigger.ManualClose ? "YES" : null },
        { "tags", Tags(("scope", trigger.Scope)) },
    };

    private static YamlMap Graph(DotNetTemplateChecks checks, string template, DotNetTemplateGraph graph) => new()
    {
        { "uuid", Uuid(checks, graph.Id) },
        { "name", graph.Name },
        {
            "graph_items", graph.Items.Select((entry, index) => (object)new YamlMap
            {
                { "sortorder", index == 0 ? null : ZabbixTemplateYaml.Number(index) },
                { "color", entry.Color },
                { "yaxisside", entry.Right ? "RIGHT" : null },
                { "item", new YamlMap { { "host", template }, { "key", entry.Key } } },
            }).ToArray()
        },
    };

    private static YamlMap Override(DotNetTemplateOverride over, int step) => new()
    {
        { "name", over.Name },
        { "step", ZabbixTemplateYaml.Number(step) },
        { "filter", new YamlMap { { "conditions", new object[] { new YamlMap { { "macro", over.Macro }, { "value", over.Pattern }, { "formulaid", "A" } } } } } },
        {
            "operations", over.Operations.Select(operation => (object)new YamlMap
            {
                { "operationobject", operation.Object },
                { "operator", "REGEXP" },
                { "value", operation.Pattern },
                { "discover", operation.Discover ? "DISCOVER" : "NO_DISCOVER" },
            }).ToArray()
        },
    };

    private static YamlMap ValueMap(DotNetTemplateChecks checks, string name, params (string Value, string NewValue)[] mappings) => new()
    {
        { "uuid", Uuid(checks, "valuemap:" + name) },
        { "name", name },
        { "mappings", mappings.Select(mapping => (object)new YamlMap { { "value", mapping.Value }, { "newvalue", mapping.NewValue } }).ToArray() },
    };

    private static object[] Tags(params (string Tag, string Value)[] tags)
        => [.. tags.OrderBy(tag => tag.Tag, StringComparer.Ordinal).ThenBy(tag => tag.Value, StringComparer.Ordinal).Select(tag => (object)new YamlMap { { "tag", tag.Tag }, { "value", tag.Value } })];

    // One dashboard of two pages: the Overview's graphs have a line per application, by item name; on the Applications page each
    // widget is a graph prototype's grid of one column, sorted by name, so a row of widgets is one application's.
    private static YamlMap Dashboard(DotNetTemplateChecks checks, string template)
    {
        int reference = 0;
        string NextReference()
        {
            int n = reference++;
            var letters = new char[5];
            for (int i = 4; i >= 0; i--)
            {
                letters[i] = (char)('A' + (n % 26));
                n /= 26;
            }
            return new string(letters);
        }

        List<(int X, int Y, YamlMap Widget)> overview = [(0, 0, Widget("problems", null, 0, 0, 72, 4, [Field("STRING", "reference", NextReference())]))];
        for (int i = 0; i < OverviewGraphs.Count; i++)
        {
            (string title, string pattern) = OverviewGraphs[i];
            (int x, int y) = ((i % 3) * 24, 4 + ((i / 3) * 5));
            overview.Add((x, y, Widget("svggraph", title, x, y, 24, 5,
                [Field("STRING", "ds.0.color", "FF465C"), Field("STRING", "ds.0.items.0", pattern), Field("STRING", "reference", NextReference())])));
        }
        List<(int X, int Y, YamlMap Widget)> applications = [];
        for (int i = 0; i < Graphs.Count; i++)
        {
            (int x, int y) = ((i % 3) * 24, (i / 3) * 12);
            applications.Add((x, y, Widget("graphprototype", null, x, y, 24, 12,
            [
                Field("INTEGER", "columns", "1"),
                new YamlMap { { "type", "GRAPH_PROTOTYPE" }, { "name", "graphid.0" }, { "value", new YamlMap { { "host", template }, { "name", Graphs[i].Name } } } },
                Field("STRING", "reference", NextReference()),
                Field("INTEGER", "rows", "3"),
            ])));
        }

        // A page's widgets in the order Zabbix exports them, by column and then by row, so a comparison with an export finds
        // them where they are.
        static object[] Ordered(List<(int X, int Y, YamlMap Widget)> widgets) => [.. widgets.OrderBy(widget => widget.X).ThenBy(widget => widget.Y).Select(widget => (object)widget.Widget)];
        return new YamlMap
        {
            { "uuid", Uuid(checks, "dashboard:applications") },
            { "name", DashboardName },
            {
                "pages", new object[]
                {
                    new YamlMap { { "name", "Overview" }, { "widgets", Ordered(overview) } },
                    new YamlMap { { "name", "Applications" }, { "widgets", Ordered(applications) } },
                }
            },
        };
    }

    private static YamlMap Widget(string type, string? name, int x, int y, int width, int height, object[] fields) => new()
    {
        { "type", type },
        { "name", name },
        { "x", x == 0 ? null : ZabbixTemplateYaml.Number(x) },
        { "y", y == 0 ? null : ZabbixTemplateYaml.Number(y) },
        { "width", ZabbixTemplateYaml.Number(width) },
        { "height", ZabbixTemplateYaml.Number(height) },
        { "fields", fields },
    };

    private static YamlMap Field(string type, string name, string value) => new() { { "type", type }, { "name", name }, { "value", value } };

    /// <summary>The key with its application parameter given: what a discovered item's key is.</summary>
    /// <param name="key">A prototype's key.</param>
    /// <param name="application">The application's name.</param>
    /// <returns>The discovered key.</returns>
    public static string Discovered(string key, string application) => key.Replace(App, application, StringComparison.Ordinal);

    /// <summary>The prototypes a row of <paramref name="runtime"/> gets, by key.</summary>
    /// <param name="application">The row's application.</param>
    /// <param name="runtime">The row's runtime version.</param>
    /// <returns>The item prototypes.</returns>
    public static IReadOnlyList<DotNetTemplateItem> For(string application, string runtime)
        => [.. Items.Where(item => Discovers("ITEM_PROTOTYPE", App + ": " + item.Name, item.Discovered, application, runtime))];

    /// <summary>A runtime version's major.</summary>
    public static int Major(string runtime) => int.Parse(runtime.AsSpan(0, runtime.IndexOf('.', StringComparison.Ordinal)), NumberStyles.None, CultureInfo.InvariantCulture);
}
