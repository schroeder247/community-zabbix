// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Community.Zabbix.DotNet;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Tests;

/// <summary>
/// The "ASP.NET Core by SDK agent" templates (docs/adr/0016-dotnet-application-monitoring.md, §4) against their generator and
/// the package: the committed files are what <see cref="AspNetCoreTemplate"/> writes; every uuid is one Zabbix's API takes,
/// across both templates' four files; every prototype is named and keyed for its row; every path finds its value in what
/// <c>dotnet.app.get</c> answers, for the agent's own process serving HTTP through Kestrel and for an attached application's
/// runtime; the scripts' rows are mirrored; the triggers divide by nothing; and every macro, key, graph and widget a template
/// names is one it holds, the macros it shares with the .NET template at the same defaults. The live tests import the files
/// into each lab version and link both templates to one host.
/// </summary>
// Reads only the repository and the package: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed partial class AspNetCoreTemplateTests
{
    private const string Application = "orders-api";

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData("passive")]
    [InlineData("active")]
    public void The_committed_template_is_the_generator_s(string checks)
    {
        ZabbixTemplateChecks which = checks == "active" ? ZabbixTemplateChecks.Active : ZabbixTemplateChecks.Passive;
        string path = Path.Combine(Repository.Root, AspNetCoreTemplate.Folder, AspNetCoreTemplate.FileName(which));
        string generated = AspNetCoreTemplate.Yaml(which, ZabbixTemplateWriter.SdkVersion(), ZabbixTemplateWriter.Notice());
        if (Environment.GetEnvironmentVariable("ZABBIX_WRITE_TEMPLATES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, generated);
        }

        Assert.True(File.Exists(path) && File.ReadAllText(path) == generated,
            $"{AspNetCoreTemplate.Folder}/{AspNetCoreTemplate.FileName(which)} isn't what tests/Zabbix.Tests/AspNetCoreTemplate.cs writes: run tools/regenerate-templates.sh and review the diff.");
    }

    [Fact]
    public void Every_uuid_is_one_the_API_takes_and_none_repeats_across_both_templates_files()
    {
        string version = ZabbixTemplateWriter.SdkVersion();
        string notice = ZabbixTemplateWriter.Notice();
        List<string> uuids = [.. new[] { ZabbixTemplateChecks.Passive, ZabbixTemplateChecks.Active }
            .SelectMany(checks => new[] { AspNetCoreTemplate.Yaml(checks, version, notice), DotNetTemplate.Yaml(checks, version, notice) })
            .SelectMany(text => Uuid().Matches(text).Select(match => match.Groups[1].Value)).Where(uuid => uuid != ZabbixTemplateWriter.GroupUuid)];

        Assert.All(uuids, uuid => Assert.Matches("^[0-9a-f]{12}4[0-9a-f]{3}[89ab][0-9a-f]{15}$", uuid));
        Assert.Equal(uuids.Count, uuids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Every_prototype_is_named_and_keyed_for_its_row_and_tagged_and_the_two_templates_differ_only_in_their_checks()
    {
        string[] texts = Both();
        List<string> keys = [AspNetCoreTemplate.MasterKey, .. Rules().SelectMany(rule => rule.Items).Select(item => item.Key), .. Rules().Select(rule => rule.Key)];

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(AspNetCoreTemplate.Applications.Items, item => Assert.Equal([AspNetCoreTemplate.App], ZabbixItemKey.Parse(item.Key).Parameters.Take(1)));
        Assert.All(AspNetCoreTemplate.Routes.Items, item => Assert.Equal([AspNetCoreTemplate.App, AspNetCoreTemplate.Route], ZabbixItemKey.Parse(item.Key).Parameters.Take(2)));
        Assert.All(Rules(), rule =>
        {
            Assert.All(rule.AllTriggers, trigger => Assert.StartsWith(rule.NamePrefix, trigger.Name, StringComparison.Ordinal));
            Assert.All(rule.Graphs, graph => Assert.StartsWith(rule.NamePrefix, graph.Name, StringComparison.Ordinal));
            Assert.All(rule.Items, item =>
            {
                Assert.Equal(ZabbixTemplateItemKind.Dependent, item.Kind);
                Assert.False(string.IsNullOrWhiteSpace(item.Description), item.Key);
                Assert.NotNull(item.Path);
            });
        });
        Assert.Equal(Normalized(texts[0], ZabbixTemplateChecks.Passive), Normalized(texts[1], ZabbixTemplateChecks.Active));
    }

    [Fact]
    public void The_master_names_the_package_s_key_its_default_meters_and_the_macros_the_NET_template_filters_by()
    {
        ZabbixItemKey master = ZabbixItemKey.Parse(AspNetCoreTemplate.MasterKey);

        Assert.Equal(ZabbixDotNetKeys.Get, master.Name);
        Assert.Equal(["{$DOTNET.APP.MATCHES}", "{$DOTNET.APP.NOT_MATCHES}"], master.Parameters.Take(2));
        Assert.All(master.Parameters.Skip(2), meter => Assert.Contains(meter, ZabbixDotNetSettings.DefaultMeters));
        Assert.Equal(ZabbixTemplateItemKind.Agent, AspNetCoreTemplate.Master.Kind);
        Assert.All(Rules(), rule => Assert.Equal((ZabbixTemplateItemKind.Dependent, AspNetCoreTemplate.MasterKey), (rule.Kind, rule.Master)));
        Assert.All(Rules().SelectMany(rule => rule.Items), item => Assert.Contains(item.Master, new[] { AspNetCoreTemplate.MasterKey, AspNetCoreTemplate.AppDataKey, AspNetCoreTemplate.RouteDataKey }));
    }

    [Fact]
    public async Task Each_path_finds_its_value_in_what_the_agent_s_own_process_answers_while_it_serves_HTTP_through_Kestrel()
    {
        string prefix = "/zbxtest-" + Guid.NewGuid().ToString("N")[..8];
        string ok = prefix + "/ok/{id}", fail = prefix + "/fail";
        await using DotNetHarness harness = DotNetHarness.Create();
        await using WebApplication server = await ServeAsync(app =>
        {
            app.MapGet(ok, (string id) => "order " + id);
            app.MapGet(fail, () => Results.StatusCode(500));
        });
        string key = $"dotnet.app.get[^agent-self$,,{AspNetCoreTemplate.HostingMeter},{AspNetCoreTemplate.KestrelMeter}]";
        await harness.AskAsync(key);                                                    // starts the in-process listener
        using var client = new HttpClient { BaseAddress = Address(server) };

        for (int i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri(prefix + "/ok/" + i, UriKind.Relative), Ct)).StatusCode);
        for (int i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync(new Uri(fail, UriKind.Relative), Ct)).StatusCode);
        // The server records a request's duration once its response has gone: intervals close until every one is in.
        JsonElement master = await ClosedAsync(harness, key, read =>
            Value(AspNetCoreTemplate.RouteData(read, "agent-self", ok), "item:route.requests") == 5 && Value(AspNetCoreTemplate.RouteData(read, "agent-self", fail), "item:route.requests") == 2);
        JsonElement data = AspNetCoreTemplate.ApplicationData(master, "agent-self")!.Value;

        Assert.Equal(["agent-self"], AspNetCoreTemplate.ApplicationRows(master));
        Assert.Contains(("agent-self", ok), AspNetCoreTemplate.RouteRows(master));
        Assert.Contains(("agent-self", fail), AspNetCoreTemplate.RouteRows(master));
        // Other tests' servers share the process's meters: the application's totals are at least this test's.
        Assert.True(Value(data, "item:app.requests") >= 7);
        Assert.True(Value(data, "item:app.5xx") >= 2);
        Assert.True(Value(data, "item:app.in-progress") > 0);
        Assert.True(Value(data, "item:app.active") >= 0);
        Assert.True(Value(data, "item:kestrel.active") >= 1);
        Assert.Equal(0d, Value(data, "item:app.limits"));
        Assert.All(new[] { "item:kestrel.rejected", "item:kestrel.queued", "item:kestrel.queued-requests", "item:kestrel.upgraded" }, id => Assert.True(Value(data, id) >= 0, id));
        JsonElement okSeries = AspNetCoreTemplate.RouteData(master, "agent-self", ok)!.Value;
        JsonElement failSeries = AspNetCoreTemplate.RouteData(master, "agent-self", fail)!.Value;
        Assert.Equal([5, 0], Values(okSeries, "item:route.requests", "item:route.5xx"));
        Assert.True(Value(okSeries, "item:route.in-progress") > 0);
        Assert.Equal([2, 2], Values(failSeries, "item:route.requests", "item:route.5xx"));
        Assert.Null(Value(failSeries, "item:route.p95"));                                // no 1xx–4xx series: discarded

        // A percentile is the interval's: one more request in the interval that closes gives the route's and the application's.
        JsonElement measured = await ClosedAsync(harness, key, read => Value(AspNetCoreTemplate.RouteData(read, "agent-self", ok), "item:route.p95") is not null, async () =>
        {
            using HttpResponseMessage response = await client.GetAsync(new Uri(prefix + "/ok/p", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        });
        Assert.True(Value(AspNetCoreTemplate.RouteData(measured, "agent-self", ok), "item:route.p95") > 0);
        Assert.True(Value(AspNetCoreTemplate.ApplicationData(measured, "agent-self"), "item:app.p95") > 0);
    }

    [Theory]
    [InlineData("8.0.11")]
    [InlineData("10.0.14")]
    public async Task Each_path_finds_its_value_in_what_an_attached_application_s_runtime_gives(string runtime)
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.Applications.Add(Application));
        harness.Process(1234, runtime, serviceName: Application);
        FakeSession session = await harness.AttachAsync("dotnet.app.get");
        const string Hosting = AspNetCoreTemplate.HostingMeter, Kestrel = AspNetCoreTemplate.KestrelMeter;
        const string Tags = ",network.protocol.version=1.1,url.scheme=https";

        session.Push(
            new ZabbixDotNetIntervalClosed(),
            new ZabbixDotNetCounterSample("cpu-usage", false, 3.2, "%"),                    // before .NET 9 the runtime's counters come too
            new ZabbixDotNetHistogramValue(Hosting, "http.server.request.duration", "s", "http.request.method=GET,http.response.status_code=200,http.route=orders/{id}" + Tags, 0.01, 0.08, 0.2, 90, 1.8),
            new ZabbixDotNetHistogramValue(Hosting, "http.server.request.duration", "s", "http.request.method=POST,http.response.status_code=201,http.route=orders/{id}" + Tags, 0.05, 0.3, 0.4, 10, 1.2),
            new ZabbixDotNetHistogramValue(Hosting, "http.server.request.duration", "s", "error.type=System.InvalidOperationException,http.request.method=GET,http.response.status_code=500,http.route=fail" + Tags, 1, 2, 2, 4, 6),
            new ZabbixDotNetHistogramValue(Hosting, "http.server.request.duration", "s", "aspnetcore.request.is_unhandled=True,http.request.method=GET,http.response.status_code=404" + Tags, 0.001, 0.002, 0.002, 6, 0.01),
            new ZabbixDotNetUpDownValue(Hosting, "http.server.active_requests", "{request}", "http.request.method=GET,url.scheme=https", -2),
            new ZabbixDotNetUpDownValue(Kestrel, "kestrel.active_connections", "{connection}", "network.transport=tcp,network.type=ipv4,server.address=0.0.0.0,server.port=8080", 12),
            new ZabbixDotNetCounterValue(Kestrel, "kestrel.rejected_connections", "{connection}", "network.transport=tcp,network.type=ipv4,server.address=0.0.0.0,server.port=8080", null, 4),
            new ZabbixDotNetLimitReached(Histograms: true));
        JsonElement master = DotNetTesting.Json((await harness.AskAsync(AnswerKey)).Value!);
        JsonElement data = AspNetCoreTemplate.ApplicationData(master, Application)!.Value;
        JsonElement orders = AspNetCoreTemplate.RouteData(master, Application, "orders/{id}")!.Value;
        JsonElement fail = AspNetCoreTemplate.RouteData(master, Application, "fail")!.Value;

        Assert.Equal([Application], AspNetCoreTemplate.ApplicationRows(master));
        Assert.Equal([(Application, "fail"), (Application, "orders/{id}")], AspNetCoreTemplate.RouteRows(master));          // the unmatched 404s make no row
        Assert.Equal([110, 4, 9.01, 0.3], Values(data, "item:app.requests", "item:app.5xx", "item:app.in-progress", "item:app.p95"));
        Assert.Equal([-2, 12, 4, 0, 0, 0, 1], Values(data, "item:app.active", "item:kestrel.active", "item:kestrel.rejected", "item:kestrel.queued", "item:kestrel.queued-requests", "item:kestrel.upgraded", "item:app.limits"));
        Assert.Equal([100, 0, 3, 0.3], Values(orders, "item:route.requests", "item:route.5xx", "item:route.in-progress", "item:route.p95"));
        Assert.Equal([4, 4, 6, null], Values(fail, "item:route.requests", "item:route.5xx", "item:route.in-progress", "item:route.p95"));

        // An interval without a request: the runtime gives the series no percentiles, so the p95 path finds nothing and its
        // item keeps its last value, while the running counts stand.
        session.Push(new ZabbixDotNetHistogramValue(Hosting, "http.server.request.duration", "s", "http.request.method=GET,http.response.status_code=200,http.route=orders/{id}" + Tags, null, null, null, 0, 0),
            new ZabbixDotNetHistogramValue(Hosting, "http.server.request.duration", "s", "http.request.method=POST,http.response.status_code=201,http.route=orders/{id}" + Tags, null, null, null, 0, 0));
        JsonElement quiet = AspNetCoreTemplate.RouteData(DotNetTesting.Json((await harness.AskAsync(AnswerKey)).Value!), Application, "orders/{id}")!.Value;

        Assert.Equal([100, null], Values(quiet, "item:route.requests", "item:route.p95"));
    }

    [Fact]
    public void Every_JSONPath_is_the_one_its_data_renders_and_a_route_s_selection_escapes_nothing_Zabbix_does()
    {
        Assert.Equal("$.instruments['http.server.request.duration'].series[?(@.tags['http.response.status_code'] =~ \"^5\")].count.sum()",
            Item("item:app.5xx").Path!.Text);
        Assert.Equal("$[*]['sum'].sum()", Item("item:route.in-progress").Path!.Text);
        Assert.Equal("$[?(@.tags['http.response.status_code'] =~ \"^[1-4]\")].p95.max()", Item("item:route.p95").Path!.Text);
        Assert.Equal("$[?(@.name == \"{#DOTNET.APP}\")].instruments['http.server.request.duration'].series[?(@.tags['http.route'] == \"{#HTTP.ROUTE}\")]",
            Item("item:route.get").Path!.Text);
        // A sum of no 5xx series fails, so its step sets 0 and the change per second counts on; a p95 that finds nothing is discarded.
        Assert.Equal(("CUSTOM_VALUE", "0"), (Item("item:route.5xx").Path!.Step.ErrorHandler, Item("item:route.5xx").Path!.Step.ErrorHandlerParameter));
        Assert.Equal("DISCARD_VALUE", Item("item:route.p95").Path!.Step.ErrorHandler);
        Assert.All(Rules().SelectMany(rule => rule.Items).Where(item => item.Key.Contains(".rate[", StringComparison.Ordinal)),
            item => Assert.Equal([ZabbixTemplateStep.ChangePerSecond], item.Steps));
    }

    [Fact]
    public void The_two_item_triggers_divide_by_nothing_and_read_their_rule_s_items_with_the_row_s_context()
    {
        HashSet<string> keys = [.. Rules().SelectMany(rule => rule.Items).Select(item => item.Key)];

        Assert.All(Rules().SelectMany(rule => rule.AllTriggers), trigger =>
        {
            Assert.All(TemplateKey().Matches(trigger.Expression), match => Assert.Contains(match.Groups[1].Value, keys));
            Assert.DoesNotMatch(@"\)\s*/\s*[a-z]", trigger.Expression);                    // a function's value is never a divisor
        });
        Assert.All(AspNetCoreTemplate.Applications.AllTriggers, trigger => Assert.DoesNotContain(AspNetCoreTemplate.Route, trigger.Expression, StringComparison.Ordinal));
        Assert.All(AspNetCoreTemplate.Routes.Triggers, trigger => Assert.Contains(":\"" + AspNetCoreTemplate.App + ":" + AspNetCoreTemplate.Route + "\"}", trigger.Expression, StringComparison.Ordinal));
        Assert.Contains("MaxHistograms", Item("item:app.limits").Triggers.Single().EventName, StringComparison.Ordinal);
        Assert.Contains("MaxTimeSeries", Item("item:app.limits").Triggers.Single().Description, StringComparison.Ordinal);
        Assert.All(new[] { Item("item:app.p95"), Item("item:route.p95") }, item => Assert.Contains("upper bound", item.Description, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_macro_key_graph_and_widget_a_template_names_is_one_it_holds_and_the_shared_macros_have_the_NET_template_s_defaults()
    {
        HashSet<string> keys = [AspNetCoreTemplate.MasterKey, .. Rules().SelectMany(rule => rule.Items).Select(item => item.Key)];
        List<string> named = [.. Rules().SelectMany(rule => rule.Items).SelectMany(item => (string?[])[item.Key, item.Delay, item.Path?.Text])
            .Concat(Rules().SelectMany(rule => rule.AllTriggers).SelectMany(trigger => (string?[])[trigger.Expression, trigger.EventName]))
            .Concat(Rules().SelectMany(rule => rule.Filter.Select(condition => condition.Pattern)))
            .Concat(Rules().SelectMany(rule => (string?[])[rule.Lifetime, rule.EnabledLifetime]))
            .Concat([AspNetCoreTemplate.MasterKey, AspNetCoreTemplate.Master.Delay])
            .OfType<string>()];
        HashSet<string> used = [.. named.SelectMany(text => Macro().Matches(text).Select(match => "{$" + match.Groups[1].Value + "}"))];

        Assert.Equal(AspNetCoreTemplate.Macros.Select(macro => macro.Name).Order(StringComparer.Ordinal), used.Order(StringComparer.Ordinal));
        Assert.All(AspNetCoreTemplate.Macros, macro => Assert.False(string.IsNullOrWhiteSpace(macro.Description), macro.Name));
        Assert.All(AspNetCoreTemplate.Macros.Where(macro => macro.Name.StartsWith("{$DOTNET.", StringComparison.Ordinal)),
            macro => Assert.Equal(DotNetTemplate.Macros.Single(other => other.Name == macro.Name).Value, macro.Value));
        Assert.All(Rules().SelectMany(rule => rule.Graphs).SelectMany(graph => graph.Items), entry => Assert.Contains(entry.Key, keys));
        Assert.All(Rules().SelectMany(rule => rule.Filter), condition => Assert.False(condition.Pattern.StartsWith('@'), condition.Pattern));
        // Each Overview pattern meets an application's item and no route's, whose names don't say "HTTP".
        Assert.All(AspNetCoreTemplate.OverviewGraphs, graph =>
        {
            Regex pattern = new("^" + Regex.Escape(graph.Pattern).Replace(@"\*", ".*", StringComparison.Ordinal) + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            Assert.Contains(AspNetCoreTemplate.Applications.Items, item => pattern.IsMatch(AspNetCoreTemplate.Applications.NamePrefix + item.Name));
            Assert.DoesNotContain(AspNetCoreTemplate.Routes.Items, item => pattern.IsMatch(AspNetCoreTemplate.Routes.NamePrefix + item.Name));
        });
        foreach (string text in Both())
            Assert.All(Rules().SelectMany(rule => rule.Graphs), graph => Assert.Contains("name: '" + graph.Name + "'", text, StringComparison.Ordinal));
    }

    [Fact]
    public void The_description_ends_with_the_notice_and_the_vendor_names_the_SDK_s_version()
    {
        string notice = ZabbixTemplateWriter.Notice();
        string version = ZabbixTemplateWriter.SdkVersion();

        Assert.All(Both(), text =>
        {
            Assert.Contains("\n        " + notice + "\n", text, StringComparison.Ordinal);
            Assert.Contains("      vendor:\n        name: " + ZabbixTemplateWriter.Vendor + "\n        version: " + ZabbixTemplateYaml.Scalar(version) + "\n", text, StringComparison.Ordinal);
        });
    }

    private const string AnswerKey = "dotnet.app.get[,," + AspNetCoreTemplate.HostingMeter + "," + AspNetCoreTemplate.KestrelMeter + "]";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ZabbixTemplateRule[] Rules() => [AspNetCoreTemplate.Applications, AspNetCoreTemplate.Routes];

    private static ZabbixTemplateItem Item(string id) => Rules().SelectMany(rule => rule.Items).Single(item => item.Id == id);

    // The value an item's path gives for its input, as Zabbix's JSONPath would: null where it would discard, and for no input.
    private static double? Value(JsonElement? input, string id) => input is not { } found ? null : Item(id).Path switch
    {
        AspNetCorePath path => path.Find(found),
        AspNetCoreSelection { Text: "$.limits.length()" } => found.TryGetProperty("limits", out JsonElement limits) ? limits.GetArrayLength() : 0,
        _ => throw new InvalidOperationException($"{id} selects JSON rather than reading a value"),
    };

    // Closes the in-process listener's intervals on the harness's clock, a tenth of a second apart, until what the key answers
    // meets the condition; before each, what gives the next interval its measurements.
    private static async Task<JsonElement> ClosedAsync(DotNetHarness harness, string key, Func<JsonElement, bool> met, Func<Task>? before = null)
    {
        for (int attempt = 1; ; attempt++)
        {
            if (before is not null) await before();
            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
            harness.Time.Advance(Interval);
            JsonElement read = DotNetTesting.Json((await harness.AskAsync(key)).Value!);
            if (met(read)) return read;
            Assert.True(attempt < 100, $"100 intervals closed and {key} still doesn't hold what the test asks: {read.GetRawText()}");
        }
    }

    // The values of several items' paths, rounded as a check of floating-point sums needs.
    private static double?[] Values(JsonElement input, params string[] ids) => [.. ids.Select(id => Value(input, id) is { } value ? Math.Round(value, 9) : (double?)null)];

    private static string[] Both()
    {
        string version = ZabbixTemplateWriter.SdkVersion();
        string notice = ZabbixTemplateWriter.Notice();
        return [AspNetCoreTemplate.Yaml(ZabbixTemplateChecks.Passive, version, notice), AspNetCoreTemplate.Yaml(ZabbixTemplateChecks.Active, version, notice)];
    }

    // The text with its template's name, its active checks' type and its uuids written alike.
    private static string Normalized(string text, ZabbixTemplateChecks checks)
        => ActiveType().Replace(Uuid().Replace(text.Replace(AspNetCoreTemplate.Name(checks), "<template>", StringComparison.Ordinal), "uuid: <uuid>"), string.Empty);

    // A server of the test process on a port of its own, its routes mapped by the test; quiet.
    private static async Task<WebApplication> ServeAsync(Action<WebApplication> map)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        map(app);
        await app.StartAsync(Ct);
        return app;
    }

    private static Uri Address(WebApplication app) => new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());

    [GeneratedRegex(@"uuid: ([0-9a-f]{32})")]
    private static partial Regex Uuid();

    [GeneratedRegex(@"(?m)^ *type: ZABBIX_ACTIVE\n")]
    private static partial Regex ActiveType();

    [GeneratedRegex(@"\{\$([A-Z0-9._]+)(?::""[^""]*"")?\}")]
    private static partial Regex Macro();

    // A function's /T/key: up to the key's closing bracket, which no parameter of these keys holds.
    [GeneratedRegex(@"/T/([a-z0-9._-]+\[[^\]]*\])")]
    private static partial Regex TemplateKey();
}
