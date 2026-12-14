// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Community.Zabbix.DotNet;

namespace Community.Zabbix.Tests;

/// <summary>Which of a request duration's series a path reads, by their status code's class.</summary>
internal enum AspNetCoreStatus
{
    /// <summary>Every series.</summary>
    Any,

    /// <summary>The series of 5xx responses: <c>http.response.status_code</c> matches <c>^5</c>.</summary>
    ServerError,

    /// <summary>The series of 1xx–4xx responses: <c>http.response.status_code</c> matches <c>^[1-4]</c>.</summary>
    Answered,
}

/// <summary>
/// A value the ASP.NET Core template reads from a request duration's series, or from another instrument's, as data: the series a
/// status class picks, one of their fields, and how they're reduced. Its JSONPath is <see cref="Text"/>; the tests walk the same
/// path through the package's real JSON with <see cref="Find"/>.
/// </summary>
/// <param name="Instrument">The instrument, read from an application's object; <see langword="null"/>: the input is a route's series.</param>
/// <param name="Field">The series' field: <c>count</c>, <c>sum</c>, <c>p95</c> or <c>value</c>.</param>
/// <param name="Status">Which series, by their status code's class.</param>
/// <param name="Aggregate">How the values are reduced: <c>sum</c> or <c>max</c>.</param>
/// <param name="OrValue">The value a path that finds nothing sets, which goes on to the next step; <see langword="null"/>: it's discarded.</param>
internal sealed record AspNetCorePath(string? Instrument, string Field, AspNetCoreStatus Status, string Aggregate, string? OrValue) : IZabbixTemplatePath
{
    /// <summary>
    /// The JSONPath: bracketed names, since instrument and tag names hold dots; a filter's pattern in double quotes; the field
    /// <c>sum</c> in brackets, so it never reads as the function of the same name.
    /// </summary>
    public string Text
    {
        get
        {
            string series = Status switch
            {
                AspNetCoreStatus.ServerError => "[?(@.tags['http.response.status_code'] =~ \"^5\")]",
                AspNetCoreStatus.Answered => "[?(@.tags['http.response.status_code'] =~ \"^[1-4]\")]",
                _ => "[*]",
            };
            string member = Field == "sum" ? "['sum']" : "." + Field;
            return (Instrument is null ? "$" : $"$.instruments['{Instrument}'].series") + series + member + "." + Aggregate + "()";
        }
    }

    /// <inheritdoc/>
    public ZabbixTemplateStep Step => OrValue is { } value ? ZabbixTemplateStep.JsonPathOr(Text, value) : ZabbixTemplateStep.JsonPath(Text);

    /// <summary>
    /// The value the path gives for <paramref name="input"/>, or <see langword="null"/> where Zabbix's JSONPath would fail and
    /// discard it: an aggregate of no values fails (7.0.32 <c>jsonpath.c</c>, "cannot apply aggregation function to empty array").
    /// </summary>
    /// <param name="input">An application's object of <c>dotnet.app.get</c>, or a route's series.</param>
    /// <returns>The value.</returns>
    public double? Find(JsonElement input)
    {
        double? fallback = OrValue is { } value ? double.Parse(value, CultureInfo.InvariantCulture) : null;
        JsonElement series = input;
        if (Instrument is not null
            && !(input.TryGetProperty("instruments", out JsonElement instruments) && instruments.TryGetProperty(Instrument, out JsonElement instrument) && instrument.TryGetProperty("series", out series)))
            return fallback;
        List<double> values = [];
        foreach (JsonElement one in series.EnumerateArray())
        {
            string status = one.GetProperty("tags").TryGetProperty("http.response.status_code", out JsonElement code) ? code.GetString() ?? string.Empty : string.Empty;
            bool chosen = Status switch
            {
                AspNetCoreStatus.ServerError => Regex.IsMatch(status, "^5", RegexOptions.CultureInvariant),
                AspNetCoreStatus.Answered => Regex.IsMatch(status, "^[1-4]", RegexOptions.CultureInvariant),
                _ => true,
            };
            if (chosen && one.TryGetProperty(Field, out JsonElement measured)) values.Add(measured.GetDouble());
        }
        if (values.Count == 0) return fallback;
        return Aggregate == "max" ? values.Max() : values.Sum();
    }
}

/// <summary>A JSONPath that picks a part of the master's JSON: its failure is discarded, or sets <paramref name="OrValue"/>.</summary>
/// <param name="Text">The JSONPath.</param>
/// <param name="OrValue">The value a path that finds nothing sets; <see langword="null"/>: it's discarded.</param>
internal sealed record AspNetCoreSelection(string Text, string? OrValue = null) : IZabbixTemplatePath
{
    /// <inheritdoc/>
    public ZabbixTemplateStep Step => OrValue is { } value ? ZabbixTemplateStep.JsonPathOr(Text, value) : ZabbixTemplateStep.JsonPath(Text);
}

/// <summary>
/// The "ASP.NET Core by SDK agent" templates, passive and active (docs/adr/0016-dotnet-application-monitoring.md, §4), as
/// data: one master on <c>dotnet.app.get</c> reads every application's ASP.NET Core and Kestrel instruments, a dependent rule
/// finds the applications that publish them and another their routes, as Zabbix's own "OS processes" template reads
/// <c>proc.get</c>, and every item depends on that master. <c>AspNetCoreTemplateTests</c> holds the committed files to what
/// this writes; <c>tools/regenerate-templates.sh</c> writes them to <c>templates/aspnetcore/</c>.
/// </summary>
/// <remarks>
/// Zabbix 7.0 has no nested discovery, so the routes can't be a rule of each application's; one master across the
/// applications gives the rows of both rules and every value from one snapshot. Its keys don't clash with the ".NET
/// applications" template's, so a host takes both, and the four <c>{$DOTNET.*}</c> macros they share have the same defaults.
/// </remarks>
internal static class AspNetCoreTemplate
{
    /// <summary>Where the templates are, from the repository's root.</summary>
    public const string Folder = "templates/aspnetcore";

    /// <summary>The application's discovery macro.</summary>
    public const string App = "{#DOTNET.APP}";

    /// <summary>The route's discovery macro: <c>http.route</c>'s, as <c>ZabbixMeterNaming.Macro</c> names a tag's macro.</summary>
    public const string Route = "{#HTTP.ROUTE}";

    /// <summary>The meter of ASP.NET Core's hosting: the request duration and the active requests.</summary>
    public const string HostingMeter = "Microsoft.AspNetCore.Hosting";

    /// <summary>The meter of Kestrel: its connections, queues and rejections.</summary>
    public const string KestrelMeter = "Microsoft.AspNetCore.Server.Kestrel";

    /// <summary>The request duration's histogram.</summary>
    public const string Duration = "http.server.request.duration";

    /// <summary>The dashboard's name.</summary>
    public const string DashboardName = "ASP.NET Core";

    /// <summary>The guide the description points to.</summary>
    public const string Guide = "https://github.com/schroeder247/community-zabbix/blob/main/docs/guides/dotnet-applications.md#aspnet-core";

    /// <summary>The master: every application's instruments of ASP.NET Core's hosting and Kestrel, filtered by the shared macros.</summary>
    public static string MasterKey { get; } = $"{ZabbixDotNetKeys.Get}[{{$DOTNET.APP.MATCHES}},{{$DOTNET.APP.NOT_MATCHES}},{HostingMeter},{KestrelMeter}]";

    /// <summary>An application's part of the master.</summary>
    public static string AppDataKey { get; } = Key("aspnetcore.app.get");

    /// <summary>A route's series of the master.</summary>
    public static string RouteDataKey { get; } = RouteKey("aspnetcore.route.get");

    /// <summary>The applications that publish ASP.NET Core's or Kestrel's instruments, in the agent's order, by name.</summary>
    public const string ApplicationsScript = """
        // The applications that publish ASP.NET Core's or Kestrel's instruments, in the agent's order: by name.
        var applications = JSON.parse(value), rows = [];
        for (var i = 0; i < applications.length; i++) {
            var instruments = applications[i].instruments || {};
            if (instruments['http.server.request.duration'] || instruments['http.server.active_requests'] || instruments['kestrel.active_connections']) {
                rows.push({'{#DOTNET.APP}': applications[i].name});
            }
        }
        return JSON.stringify(rows);
        """;

    /// <summary>A row per application and route that served a request: the route as ASP.NET Core wrote it, an empty one left out.</summary>
    public const string RoutesScript = """
        // A row per application and route that served a request, as ASP.NET Core wrote the route; a request no route matched has none.
        var applications = JSON.parse(value), rows = [];
        for (var i = 0; i < applications.length; i++) {
            var duration = (applications[i].instruments || {})['http.server.request.duration'], seen = {};
            if (!duration) {
                continue;
            }
            for (var j = 0; j < duration.series.length; j++) {
                var route = duration.series[j].tags['http.route'];
                if (!route || seen.hasOwnProperty(route)) {
                    continue;
                }
                seen[route] = true;
                rows.push({'{#DOTNET.APP}': applications[i].name, '{#HTTP.ROUTE}': route});
            }
        }
        return JSON.stringify(rows);
        """;

    /// <summary>The template's macros, by name; the four <c>{$DOTNET.*}</c> ones are the ".NET applications" template's too.</summary>
    public static IReadOnlyList<ZabbixTemplateMacro> Macros { get; } =
    [
        new("{$ASPNETCORE.5XX.MAX}", "5", "The share of requests answered with a 5xx status over five minutes, in percent, above which a problem is raised: an application's, or a route's with {#DOTNET.APP}:{#HTTP.ROUTE} as context."),
        new("{$ASPNETCORE.KESTREL.REJECTED.MAX}", "0", "Connections per second Kestrel may reject at every check of five minutes before a problem is raised. Kestrel rejects a connection only past a MaxConcurrentConnections someone set."),
        new("{$ASPNETCORE.LOST.DISABLE}", "1h", "How long an application or a route no longer discovered keeps its items enabled: a restart takes a route away until it serves a request again."),
        new("{$ASPNETCORE.REQUEST.DURATION.MAX}", "1", "The mean request duration over five minutes, in seconds, above which a problem is raised: an application's, or a route's with {#DOTNET.APP}:{#HTTP.ROUTE} as context."),
        new("{$ASPNETCORE.ROUTE.MATCHES}", ".*", "Discover the routes that match this regular expression."),
        new("{$ASPNETCORE.ROUTE.NOT_MATCHES}", "CHANGE_IF_NEEDED", "Leave out the routes that match this regular expression."),
        new("{$DOTNET.APP.LOST.DELETE}", "7d", "How long the items of an application or a route no longer discovered are kept. The .NET applications template has this macro too."),
        new("{$DOTNET.APP.MATCHES}", ".*", "Read the applications whose names match this regular expression: the agent reads and attaches to them, so .NET's regular expressions apply. The .NET applications template filters by this macro too."),
        new("{$DOTNET.APP.NOT_MATCHES}", "CHANGE_IF_NEEDED", "Leave out the applications whose names match this regular expression. The .NET applications template filters by this macro too."),
        new("{$DOTNET.METRICS.INTERVAL}", "10s", "How often the applications' measures are read. Make it the agent's Meters.Interval, 10 seconds by default: a check between two intervals gives the last values again."),
    ];

    /// <summary>The template-level master, which every rule and prototype depends on.</summary>
    public static ZabbixTemplateItem Master { get; } = new("item:get", "Get ASP.NET Core data", MasterKey)
    {
        Kind = ZabbixTemplateItemKind.Agent,
        Delay = "{$DOTNET.METRICS.INTERVAL}",
        History = "0",
        ValueType = "TEXT",
        Description = "Every application the agent reads, filtered by {$DOTNET.APP.MATCHES} and {$DOTNET.APP.NOT_MATCHES}, with its ASP.NET Core and Kestrel instruments, as JSON: the master of the rules and of every item. It keeps no history.",
        Component = "raw",
    };

    /// <summary>The applications' rule.</summary>
    public static ZabbixTemplateRule Applications { get; } = new("rule:applications", "ASP.NET Core applications discovery", "aspnetcore.app.discovery")
    {
        Kind = ZabbixTemplateItemKind.Dependent,
        Master = MasterKey,
        Lifetime = "{$DOTNET.APP.LOST.DELETE}",
        EnabledLifetimeType = "DISABLE_AFTER",
        EnabledLifetime = "{$ASPNETCORE.LOST.DISABLE}",
        Description = "The applications that publish ASP.NET Core's or Kestrel's instruments: {#DOTNET.APP} names each. The rows are worked out from the master's value, and discarded while they stay the same for an hour.",
        NamePrefix = App + ": ",
        Tags = [("application", App)],
        Steps = [ZabbixTemplateStep.JavaScript(ApplicationsScript), ZabbixTemplateStep.Heartbeat("1h")],
        Items = ApplicationItems(),
        Triggers =
        [
            ServerErrors("trigger:app.5xx", App + ": High share of HTTP 5xx responses", App + ": More than {0}% of HTTP responses were 5xx for 5m", Key(Count, "*", "5xx"), Key(Count, "*"), "\"" + App + "\"",
                "More than the threshold's share of the application's requests were answered with a 5xx status over five minutes: look at the routes' shares, and at the exceptions the application logs."),
            Slow("trigger:app.slow", App + ": Slow HTTP responses", Key(InProgress, "*"), Key(Count, "*"), "\"" + App + "\"",
                "The application's requests took longer than the threshold on average over five minutes: look at the routes' durations, the thread pool's queue and the GC's pause time."),
        ],
        Graphs =
        [
            new("graph:app.requests", App + ": HTTP requests", [(Key(Count, "*"), "199C0D", false), (Key(Count, "*", "5xx"), "F63100", false)]),
            new("graph:app.duration", App + ": HTTP request duration", [(Key(P95, "*"), "2774A4", false), (Key(InProgress, "*"), "F7941D", true)]),
            new("graph:kestrel.connections", App + ": Kestrel connections",
                [(Key("kestrel.active_connections"), "199C0D", false), (Key("kestrel.queued_connections"), "F63100", false), (Key("kestrel.upgraded_connections"), "2774A4", false), (Key("kestrel.rejected_connections.rate"), "A54F10", true)]),
        ],
    };

    /// <summary>The routes' rule.</summary>
    public static ZabbixTemplateRule Routes { get; } = new("rule:routes", "ASP.NET Core routes discovery", "aspnetcore.route.discovery")
    {
        Kind = ZabbixTemplateItemKind.Dependent,
        Master = MasterKey,
        Filter = [new(Route, "{$ASPNETCORE.ROUTE.MATCHES}"), new(Route, "{$ASPNETCORE.ROUTE.NOT_MATCHES}", NotMatches: true)],
        Lifetime = "{$DOTNET.APP.LOST.DELETE}",
        EnabledLifetimeType = "DISABLE_AFTER",
        EnabledLifetime = "{$ASPNETCORE.LOST.DISABLE}",
        Description = "A row per application and route that served a request: {#DOTNET.APP} names the application and {#HTTP.ROUTE} the route as ASP.NET Core wrote it. Requests that matched no route count in the application's totals only. The rows are worked out from the master's value, and discarded while they stay the same for an hour.",
        NamePrefix = App + ": " + Route + ": ",
        Tags = [("application", App), ("route", Route)],
        Steps = [ZabbixTemplateStep.JavaScript(RoutesScript), ZabbixTemplateStep.Heartbeat("1h")],
        Items = RouteItems(),
        Triggers =
        [
            ServerErrors("trigger:route.5xx", App + ": " + Route + ": High share of 5xx responses", App + ": " + Route + ": More than {0}% of responses were 5xx for 5m", RouteKey(Count, "5xx"), RouteKey(Count), "\"" + App + ":" + Route + "\"",
                "More than the threshold's share of the route's requests were answered with a 5xx status over five minutes. A quiet route fires on few requests: give it its own threshold with {#DOTNET.APP}:{#HTTP.ROUTE} as context."),
            Slow("trigger:route.slow", App + ": " + Route + ": Slow responses", RouteKey(InProgress), RouteKey(Count), "\"" + App + ":" + Route + "\"",
                "The route's requests took longer than the threshold on average over five minutes. A route that is slow by design takes its own threshold with {#DOTNET.APP}:{#HTTP.ROUTE} as context."),
        ],
        Graphs =
        [
            new("graph:route.requests", App + ": " + Route + ": requests", [(RouteKey(Count), "199C0D", false), (RouteKey(Count, "5xx"), "F63100", false)]),
            new("graph:route.duration", App + ": " + Route + ": request duration", [(RouteKey(P95), "2774A4", false)]),
        ],
    };

    /// <summary>The Overview page's graphs: a line per application, by item name; no route's name matches a pattern.</summary>
    public static IReadOnlyList<(string Name, string Pattern)> OverviewGraphs { get; } =
    [
        ("HTTP requests per second", "*: HTTP requests per second"),
        ("HTTP 5xx responses per second", "*: HTTP 5xx responses per second"),
        ("HTTP request duration, p95", "*: HTTP request duration, p95"),
        ("HTTP requests in progress, mean", "*: HTTP requests in progress, mean"),
        ("Active HTTP requests", "*: Active HTTP requests"),
        ("Kestrel: active connections", "*: Kestrel: active connections"),
    ];

    private const string Count = "http.server.request.duration.count.rate";
    private const string InProgress = "http.server.request.duration.sum.rate";
    private const string P95 = "http.server.request.duration.p95";

    private const string P95Description = " It is the slowest series' 95th percentile of the interval among the 1xx–4xx responses, each series a method, status code and protocol: an upper bound for their 95th percentile together, since no mix of the series can exceed every series' own. An interval without requests gives no value.";

    /// <summary>A key of the application: <c>name[{#DOTNET.APP},…]</c>.</summary>
    public static string Key(string name, params string[] parameters) => $"{name}[{string.Join(',', [App, .. parameters])}]";

    /// <summary>A key of the application's route: <c>name[{#DOTNET.APP},{#HTTP.ROUTE},…]</c>.</summary>
    public static string RouteKey(string name, params string[] parameters) => Key(name, [Route, .. parameters]);

    /// <summary>The template's technical and visible name.</summary>
    public static string Name(ZabbixTemplateChecks checks) => checks == ZabbixTemplateChecks.Active ? "ASP.NET Core by SDK agent active" : "ASP.NET Core by SDK agent";

    /// <summary>The template's file name in <see cref="Folder"/>.</summary>
    public static string FileName(ZabbixTemplateChecks checks)
        => checks == ZabbixTemplateChecks.Active ? "template_aspnetcore_sdk_agent_active.yaml" : "template_aspnetcore_sdk_agent.yaml";

    /// <summary>The file of <paramref name="checks"/>: what its uuids are made from.</summary>
    public static ZabbixTemplateFile File(ZabbixTemplateChecks checks) => new("aspnetcore", checks, Name(checks));

    /// <summary>The template's YAML, as the committed file holds it.</summary>
    /// <param name="checks">Passive or active.</param>
    /// <param name="version">The SDK's version, for the vendor.</param>
    /// <param name="notice">The trademark notice, which ends the description.</param>
    /// <returns>The file's text.</returns>
    public static string Yaml(ZabbixTemplateChecks checks, string version, string notice)
    {
        ZabbixTemplateFile file = File(checks);
        return ZabbixTemplateYaml.Write(ZabbixTemplateWriter.Comments(file.Name, "AspNetCoreTemplate.cs"), ZabbixTemplateWriter.Document(new YamlMap
        {
            { "uuid", file.Uuid("template") },
            { "template", file.Name },
            { "name", file.Name },
            { "description", Description(notice) },
            { "vendor", ZabbixTemplateWriter.VendorOf(version) },
            { "groups", ZabbixTemplateWriter.Groups() },
            { "items", new object[] { ZabbixTemplateWriter.Item(file, Master, string.Empty, [], prototype: false) } },
            { "discovery_rules", new[] { Applications, Routes }.OrderBy(rule => rule.Key, StringComparer.Ordinal).Select(rule => (object)ZabbixTemplateWriter.Rule(file, rule)).ToArray() },
            { "tags", ZabbixTemplateWriter.Tags(("class", "software"), ("target", "aspnetcore")) },
            { "macros", ZabbixTemplateWriter.Macros(Macros) },
            { "dashboards", new object[] { Dashboard(file) } },
        }));
    }

    /// <summary>The rows the applications' script gives for the master's value: the names of the applications with ASP.NET Core's or Kestrel's instruments.</summary>
    /// <param name="master">The master's value: <c>dotnet.app.get</c>'s array.</param>
    /// <returns>The applications' names, in order.</returns>
    public static IReadOnlyList<string> ApplicationRows(JsonElement master)
        => [.. master.EnumerateArray().Where(entry => entry.TryGetProperty("instruments", out JsonElement instruments)
            && (instruments.TryGetProperty(Duration, out _) || instruments.TryGetProperty("http.server.active_requests", out _) || instruments.TryGetProperty("kestrel.active_connections", out _)))
            .Select(entry => entry.GetProperty("name").GetString()!)];

    /// <summary>The rows the routes' script gives for the master's value: each application's distinct routes that aren't empty, in their order.</summary>
    /// <param name="master">The master's value: <c>dotnet.app.get</c>'s array.</param>
    /// <returns>The applications and routes.</returns>
    public static IReadOnlyList<(string Application, string Route)> RouteRows(JsonElement master)
    {
        List<(string, string)> rows = [];
        foreach (JsonElement entry in master.EnumerateArray())
        {
            if (!entry.TryGetProperty("instruments", out JsonElement instruments) || !instruments.TryGetProperty(Duration, out JsonElement duration)) continue;
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (JsonElement series in duration.GetProperty("series").EnumerateArray())
            {
                string route = series.GetProperty("tags").TryGetProperty("http.route", out JsonElement value) ? value.GetString() ?? string.Empty : string.Empty;
                if (route.Length > 0 && seen.Add(route)) rows.Add((entry.GetProperty("name").GetString()!, route));
            }
        }
        return rows;
    }

    /// <summary>An application's part of the master's value, as its "Get data" item's path picks it.</summary>
    public static JsonElement? ApplicationData(JsonElement master, string application)
        => master.EnumerateArray().Where(entry => entry.GetProperty("name").GetString() == application).Select(entry => (JsonElement?)entry).FirstOrDefault();

    /// <summary>A route's series of the master's value, as its "Get data" item's path picks them; <see langword="null"/> when there are none.</summary>
    public static JsonElement? RouteData(JsonElement master, string application, string route)
    {
        if (ApplicationData(master, application) is not { } entry || !entry.GetProperty("instruments").TryGetProperty(Duration, out JsonElement duration)) return null;
        JsonElement[] series = [.. duration.GetProperty("series").EnumerateArray().Where(one => one.GetProperty("tags").TryGetProperty("http.route", out JsonElement value) && value.GetString() == route)];
        return series.Length == 0 ? null : JsonSerializer.SerializeToElement(series);
    }

    /// <summary>A key with a row's values: what a discovered item's key is (the values need no quotes).</summary>
    public static string Discovered(string key, string application, string? route = null)
    {
        string discovered = key.Replace(App, application, StringComparison.Ordinal);
        return route is null ? discovered : discovered.Replace(Route, route, StringComparison.Ordinal);
    }

    private static string Description(string notice) => string.Join('\n',
        "The ASP.NET Core applications on a host, discovered and read by an agent built with the Community Zabbix SDK",
        "(Community.Zabbix.Agent.DotNet, AddDotNetApplications): requests, 5xx responses and durations for each application and",
        "route, active requests, and Kestrel's connections, queues and rejections, with no code in the applications. ASP.NET Core",
        "8 and later publish these meters. Zabbix's own agents don't answer these keys.",
        string.Empty,
        "One master on dotnet.app.get reads every application whose name {$DOTNET.APP.MATCHES} matches; make",
        "{$DOTNET.METRICS.INTERVAL} the agent's Meters.Interval. An attached application's runtime tracks at most 20 histogram",
        "series by default (the agent's MaxHistograms), so it shows only its first routes until that's raised; and its active",
        "requests, connections and queues count from the agent's attach, so they can be offset. The .NET applications template",
        "can be linked to the same host.",
        string.Empty,
        "Guide: " + Guide,
        string.Empty,
        notice);

    private static List<ZabbixTemplateItem> ApplicationItems()
    {
        static ZabbixTemplateItem Level(string id, string name, string instrument, string description) => new(id, name, Key(instrument))
        {
            ValueType = "FLOAT",
            Description = description + " It counts from when the agent began to read the application, an attach or, in the agent's own process, its listener's start, so it can be offset or negative.",
            Component = "kestrel",
            Master = AppDataKey,
            Path = new AspNetCorePath(instrument, "value", AspNetCoreStatus.Any, "sum", "0"),
        };
        return
        [
            new("item:app.get", "Get ASP.NET Core data", AppDataKey)
            {
                History = "0",
                ValueType = "TEXT",
                Description = "The application's part of the master: its ASP.NET Core and Kestrel instruments, as JSON. It keeps no history.",
                Component = "raw",
                Master = MasterKey,
                Path = new AspNetCoreSelection("$[?(@.name == \"" + App + "\")].first()"),
            },
            new("item:app.requests", "HTTP requests per second", Key(Count, "*"))
            {
                ValueType = "FLOAT",
                Description = "Requests the application served per second, every route, method and status summed, requests no route matched included.",
                Component = "http",
                Master = AppDataKey,
                Path = new AspNetCorePath(Duration, "count", AspNetCoreStatus.Any, "sum", "0"),
                Steps = [ZabbixTemplateStep.ChangePerSecond],
            },
            new("item:app.5xx", "HTTP 5xx responses per second", Key(Count, "*", "5xx"))
            {
                ValueType = "FLOAT",
                Description = "Requests the application answered with a 5xx status per second, by http.response.status_code.",
                Component = "http",
                Master = AppDataKey,
                Path = new AspNetCorePath(Duration, "count", AspNetCoreStatus.ServerError, "sum", "0"),
                Steps = [ZabbixTemplateStep.ChangePerSecond],
            },
            new("item:app.in-progress", "HTTP requests in progress, mean", Key(InProgress, "*"))
            {
                ValueType = "FLOAT",
                Description = "The time the application spent on requests per second: by Little's law the mean number of requests in progress, and divided by the requests per second, their mean duration. Unlike the active requests, it is exact after an attach.",
                Component = "http",
                Master = AppDataKey,
                Path = new AspNetCorePath(Duration, "sum", AspNetCoreStatus.Any, "sum", "0"),
                Steps = [ZabbixTemplateStep.ChangePerSecond],
            },
            new("item:app.p95", "HTTP request duration, p95", Key(P95, "*"))
            {
                ValueType = "FLOAT",
                Units = "s",
                Description = "The 95th percentile of the application's request durations." + P95Description,
                Component = "http",
                Master = AppDataKey,
                Path = new AspNetCorePath(Duration, "p95", AspNetCoreStatus.Answered, "max", null),
            },
            Level("item:app.active", "Active HTTP requests", "http.server.active_requests", "Requests in progress, as ASP.NET Core counts them.") with { Component = "http" },
            Level("item:kestrel.active", "Kestrel: active connections", "kestrel.active_connections", "Connections open on every endpoint of the server."),
            Level("item:kestrel.queued", "Kestrel: queued connections", "kestrel.queued_connections", "Connections waiting to start."),
            Level("item:kestrel.queued-requests", "Kestrel: queued requests", "kestrel.queued_requests", "HTTP/2 and HTTP/3 requests waiting to start on their connections."),
            Level("item:kestrel.upgraded", "Kestrel: upgraded connections", "kestrel.upgraded_connections", "HTTP/1.1 connections upgraded to another protocol, such as WebSockets, which MaxConcurrentConnections doesn't count."),
            new("item:kestrel.rejected", "Kestrel: rejected connections per second", Key("kestrel.rejected_connections.rate"))
            {
                ValueType = "FLOAT",
                Description = "Connections Kestrel rejected per second because the server's MaxConcurrentConnections were open.",
                Component = "kestrel",
                Master = AppDataKey,
                Path = new AspNetCorePath("kestrel.rejected_connections", "value", AspNetCoreStatus.Any, "sum", "0"),
                Steps = [ZabbixTemplateStep.ChangePerSecond],
                Triggers =
                [
                    new("trigger:kestrel.rejected", App + ": Kestrel is rejecting connections", "min(/T/" + Key("kestrel.rejected_connections.rate") + ",5m)>{$ASPNETCORE.KESTREL.REJECTED.MAX:\"" + App + "\"}", "WARNING", "performance")
                    {
                        EventName = App + ": Kestrel rejected more than {$ASPNETCORE.KESTREL.REJECTED.MAX:\"" + App + "\"} connections per second for 5m",
                        OperationalData = "Rejected per second: {ITEM.LASTVALUE1}",
                        Description = "Kestrel rejected connections at every check of five minutes: the server's MaxConcurrentConnections were open, so clients were turned away. Raise the limit, or add capacity.",
                    },
                ],
            },
            new("item:app.limits", "Series limits reached", Key("dotnet.app.metrics.limits"))
            {
                Description = "How many of the runtime's limits the application reached: MaxHistograms, MaxTimeSeries. A series past a limit isn't read at all.",
                Component = "runtime",
                Master = AppDataKey,
                Path = new AspNetCoreSelection("$.limits.length()", "0"),
                Steps = [ZabbixTemplateStep.Heartbeat("1h")],
                Triggers =
                [
                    new("trigger:app.limits", App + ": Not every series is read", "last(/T/" + Key("dotnet.app.metrics.limits") + ")>0", "INFO", "notice")
                    {
                        EventName = App + ": Not every series is read: raise the agent's MaxHistograms or MaxTimeSeries",
                        Description = "The application's runtime reached the number of histogram series or of series it tracks for the agent, and reads no more: routes past it are missing. Raise the agent's MaxHistograms (20 by default) or MaxTimeSeries (1000), at a cost in the application's memory, and to sharing the runtime's aggregation with dotnet-monitor or dotnet-counters at their own limits.",
                    },
                ],
            },
        ];
    }

    private static List<ZabbixTemplateItem> RouteItems() =>
    [
        new("item:route.get", "Get route data", RouteDataKey)
        {
            History = "0",
            ValueType = "TEXT",
            Description = "The route's series of the request duration, one per method, status code and protocol, as JSON. It keeps no history.",
            Component = "raw",
            Master = MasterKey,
            Path = new AspNetCoreSelection("$[?(@.name == \"" + App + "\")].instruments['" + Duration + "'].series[?(@.tags['http.route'] == \"" + Route + "\")]"),
        },
        new("item:route.requests", "requests per second", RouteKey(Count))
        {
            ValueType = "FLOAT",
            Description = "Requests the route served per second, every method and status summed.",
            Component = "http",
            Master = RouteDataKey,
            Path = new AspNetCorePath(null, "count", AspNetCoreStatus.Any, "sum", "0"),
            Steps = [ZabbixTemplateStep.ChangePerSecond],
        },
        new("item:route.5xx", "5xx responses per second", RouteKey(Count, "5xx"))
        {
            ValueType = "FLOAT",
            Description = "Requests the route answered with a 5xx status per second, by http.response.status_code.",
            Component = "http",
            Master = RouteDataKey,
            Path = new AspNetCorePath(null, "count", AspNetCoreStatus.ServerError, "sum", "0"),
            Steps = [ZabbixTemplateStep.ChangePerSecond],
        },
        new("item:route.in-progress", "requests in progress, mean", RouteKey(InProgress))
        {
            ValueType = "FLOAT",
            Description = "The time the route spent on requests per second: by Little's law its mean number of requests in progress, and divided by its requests per second, their mean duration.",
            Component = "http",
            Master = RouteDataKey,
            Path = new AspNetCorePath(null, "sum", AspNetCoreStatus.Any, "sum", "0"),
            Steps = [ZabbixTemplateStep.ChangePerSecond],
        },
        new("item:route.p95", "request duration, p95", RouteKey(P95))
        {
            ValueType = "FLOAT",
            Units = "s",
            Description = "The 95th percentile of the route's request durations." + P95Description,
            Component = "http",
            Master = RouteDataKey,
            Path = new AspNetCorePath(null, "p95", AspNetCoreStatus.Answered, "max", null),
        },
    ];

    // The share of 5xx responses over five minutes, without a division: none when no request was served, and never unknown
    // while the items have values, as Zabbix's NGINX Plus template writes it.
    private static ZabbixTemplateTrigger ServerErrors(string id, string name, string eventName, string errors, string requests, string context, string description)
        => new(id, name, "sum(/T/" + errors + ",5m)>sum(/T/" + requests + ",5m)*{$ASPNETCORE.5XX.MAX:" + context + "}/100", "WARNING", "performance")
        {
            EventName = eventName.Replace("{0}", "{$ASPNETCORE.5XX.MAX:" + context + "}", StringComparison.Ordinal),
            OperationalData = "5xx per second: {ITEM.LASTVALUE1}, requests per second: {ITEM.LASTVALUE2}",
            Description = description,
        };

    // The mean duration over five minutes, without a division: the time spent on requests against the requests times the
    // threshold, so no request means no problem.
    private static ZabbixTemplateTrigger Slow(string id, string name, string time, string requests, string context, string description)
        => new(id, name, "sum(/T/" + time + ",5m)>sum(/T/" + requests + ",5m)*{$ASPNETCORE.REQUEST.DURATION.MAX:" + context + "}", "WARNING", "performance")
        {
            EventName = name + ": mean duration above {$ASPNETCORE.REQUEST.DURATION.MAX:" + context + "} s for 5m",
            OperationalData = "In progress: {ITEM.LASTVALUE1}, requests per second: {ITEM.LASTVALUE2}",
            Description = description,
        };

    // One dashboard of three pages: the Overview's graphs have a line per application, by item name; the Applications page's
    // widgets are graph prototypes' grids of one column, so a row of widgets is one application's; on the Routes page a row is
    // one route's, its requests beside its duration.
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
        for (int i = 0; i < Applications.Graphs.Count; i++)
        {
            int x = i * 24;
            applications.Add((x, 0, ZabbixTemplateWriter.Widget("graphprototype", null, x, 0, 24, 12,
            [
                ZabbixTemplateWriter.Field("INTEGER", "columns", "1"),
                ZabbixTemplateWriter.GraphPrototypeField(file.Name, Applications.Graphs[i].Name),
                ZabbixTemplateWriter.Field("STRING", "reference", reference()),
                ZabbixTemplateWriter.Field("INTEGER", "rows", "3"),
            ])));
        }
        List<(int X, int Y, YamlMap Widget)> routes = [];
        for (int i = 0; i < Routes.Graphs.Count; i++)
        {
            int x = i * 36;
            routes.Add((x, 0, ZabbixTemplateWriter.Widget("graphprototype", null, x, 0, 36, 16,
            [
                ZabbixTemplateWriter.Field("INTEGER", "columns", "1"),
                ZabbixTemplateWriter.GraphPrototypeField(file.Name, Routes.Graphs[i].Name),
                ZabbixTemplateWriter.Field("STRING", "reference", reference()),
                ZabbixTemplateWriter.Field("INTEGER", "rows", "4"),
            ])));
        }
        return new YamlMap
        {
            { "uuid", file.Uuid("dashboard:aspnetcore") },
            { "name", DashboardName },
            {
                "pages", new object[]
                {
                    new YamlMap { { "name", "Overview" }, { "widgets", ZabbixTemplateWriter.Ordered(overview) } },
                    new YamlMap { { "name", "Applications" }, { "widgets", ZabbixTemplateWriter.Ordered(applications) } },
                    new YamlMap { { "name", "Routes" }, { "widgets", ZabbixTemplateWriter.Ordered(routes) } },
                }
            },
        };
    }
}
