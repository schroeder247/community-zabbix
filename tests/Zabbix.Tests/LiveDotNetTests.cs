// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Globalization;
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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix.Tests;

/// <summary>
/// The ".NET applications by SDK agent" and "ASP.NET Core by SDK agent" templates against every live server
/// (docs/adr/0016-dotnet-application-monitoring.md, §4): all four committed files import as they are and compare back
/// unchanged, and an active agent in the test process, linked through both active templates on one host, has its own process
/// discovered with the items the overrides give a .NET 9 or later application, as the suite's .NET 10 and .NET 11 runs both
/// are, its runtime reported as the one it runs on, the masters' values reaching the dependent items
/// through their JSONPaths and scripts, <c>dotnet.app.running</c> answering 1 for the application and 0 for a name it doesn't
/// know, and a trigger firing. Two prototypes the test adds prove the JSONPaths further: a filter on a substituted macro with
/// a comma in the tag's value, and a path that finds nothing, discarded so its item stays supported. The test process serves
/// two routes through Kestrel meanwhile, one with braces and one that fails: the ASP.NET Core template discovers the process
/// and both routes from one master, reads their requests, 5xx responses and durations, raises the failing route's 5xx problem
/// and the application's slow responses, and resolves a threshold whose macro context holds the route's braces.
/// </summary>
public sealed class LiveDotNetTests
{
    private static readonly ZabbixTemplateChecks[] Both = [ZabbixTemplateChecks.Passive, ZabbixTemplateChecks.Active];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task The_templates_import_unchanged_and_the_active_ones_read_the_test_process_on_one_host_and_fire_their_triggers(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "dotnet-apps");
        ZabbixDotNetApplication own = ZabbixDotNetApplicationItems.OwnProcess("zbx", NullLogger.Instance);
        string application = own.Name;
        string meterName = scope.Name("meter");

        // Both files as they are: imported, then compared with what the server holds, which a faithful import leaves unchanged.
        // The 7.0 format writes an override operation's object always; from the 7.2 format on an export leaves out its
        // default, ITEM_PROTOTYPE (C72XmlValidator.php 1611 and 2825 drop export_always), so 7.4 and 8.0 see the file's
        // ITEM_PROTOTYPE operations name an object their export doesn't. Nothing else may differ.
        Dictionary<ZabbixTemplateChecks, ulong> templates = [];
        List<string> conversion = version == "7.0" ? [] :
        [
            .. DotNetTemplate.Overrides.SelectMany((over, i) => over.Operations.Select((operation, j) => (operation.Object, Path: $"/templates/discovery_rules/overrides/{i}/operations/{j}/operationobject")))
                .Where(operation => operation.Object == "ITEM_PROTOTYPE").Select(operation => operation.Path + ": only in the file, \"ITEM_PROTOTYPE\""),
        ];
        foreach (ZabbixTemplateChecks checks in Both)
        {
            string source = await File.ReadAllTextAsync(Path.Combine(Repository.Root, DotNetTemplate.Folder, DotNetTemplate.FileName(checks)), Ct);
            await scope.Server.Configuration.ImportAsync(new ZabbixConfigurationImportRequest { Format = ZabbixConfigurationFormat.Yaml, Source = source, Rules = Rules() }, Ct);
            templates[checks] = (await scope.Server.RpcAsync("template.get", new { filter = new { host = new[] { DotNetTemplate.Name(checks) } }, output = new[] { "templateid" } }))[0].GetProperty("templateid").GetString() is { } id
                ? ulong.Parse(id, CultureInfo.InvariantCulture)
                : throw new InvalidOperationException($"no template {DotNetTemplate.Name(checks)} after its import");
            scope.Delete("template", [templates[checks]]);                                  // the scope deletes it last, after the host
            JsonElement comparison = await scope.Server.RpcJsonAsync("configuration.importcompare", JsonSerializer.Serialize(new Dictionary<string, object> { ["format"] = "yaml", ["source"] = source, ["rules"] = RawRules }));
            Assert.Equal(conversion, Differences(comparison, string.Empty));
        }

        // The ASP.NET Core files the same way: they have no overrides and nothing a converter changes, so nothing differs.
        Dictionary<ZabbixTemplateChecks, ulong> aspNetCore = [];
        foreach (ZabbixTemplateChecks checks in Both)
        {
            string source = await File.ReadAllTextAsync(Path.Combine(Repository.Root, AspNetCoreTemplate.Folder, AspNetCoreTemplate.FileName(checks)), Ct);
            await scope.Server.Configuration.ImportAsync(new ZabbixConfigurationImportRequest { Format = ZabbixConfigurationFormat.Yaml, Source = source, Rules = Rules() }, Ct);
            aspNetCore[checks] = (await scope.Server.RpcAsync("template.get", new { filter = new { host = new[] { AspNetCoreTemplate.Name(checks) } }, output = new[] { "templateid" } }))[0].GetProperty("templateid").GetString() is { } id
                ? ulong.Parse(id, CultureInfo.InvariantCulture)
                : throw new InvalidOperationException($"no template {AspNetCoreTemplate.Name(checks)} after its import");
            scope.Delete("template", [aspNetCore[checks]]);
            JsonElement comparison = await scope.Server.RpcJsonAsync("configuration.importcompare", JsonSerializer.Serialize(new Dictionary<string, object> { ["format"] = "yaml", ["source"] = source, ["rules"] = RawRules }));
            Assert.Equal([], Differences(comparison, string.Empty));
        }

        // The test's own prototypes on the active template's rule: a State of a name no application holds, a filter on a
        // substituted macro with a comma in the tag's value, and a path that finds nothing.
        ulong template = templates[ZabbixTemplateChecks.Active];
        ulong rule = ulong.Parse((await scope.Server.RpcAsync("discoveryrule.get", new { templateids = new[] { template }, filter = new { key_ = ZabbixDotNetKeys.Discovery }, output = new[] { "itemid" } }))[0].GetProperty("itemid").GetString()!, CultureInfo.InvariantCulture);
        ulong master = ulong.Parse((await scope.Server.RpcAsync("itemprototype.get", new { templateids = new[] { template }, filter = new { key_ = DotNetTemplate.MetricsKey }, output = new[] { "itemid" } }))[0].GetProperty("itemid").GetString()!, CultureInfo.InvariantCulture);
        string gone = DotNetTemplate.RunningKey.Replace(DotNetTemplate.App + "]", DotNetTemplate.App + "-gone]", StringComparison.Ordinal);
        await scope.Server.RpcJsonAsync("itemprototype.create", JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["hostid"] = template.ToString(CultureInfo.InvariantCulture),
            ["ruleid"] = rule.ToString(CultureInfo.InvariantCulture),
            ["name"] = DotNetTemplate.App + ": the State of a name no application holds",
            ["key_"] = gone,
            ["type"] = (int)ZabbixItemType.ZabbixActive,
            ["value_type"] = (int)ZabbixItemValueType.Unsigned,
            ["delay"] = "{$DOTNET.INFO.INTERVAL}",
        }));
        await DependentAsync(scope, template, rule, master, "zbxtest.dotnet.sold", ZabbixItemValueType.Unsigned,
            """$.instruments['zbxtest.dotnet.sold'].series[?(@.tags['colour'] == "dark,blue" && @.tags['app'] == "{#DOTNET.APP}")].value.first()""");
        await DependentAsync(scope, template, rule, master, "zbxtest.dotnet.none", ZabbixItemValueType.Float, "$.instruments['zbxtest.dotnet.none'].series[0].value");

        // A host on both active templates, its intervals short, its discovery limited to the test process and the test's routes,
        // the starvation trigger's threshold below any queue and the mean duration's at 0, so they fire at their first values,
        // and the duration's for the route with braces, by its context, far above any.
        string okRoute = "/zbxtest/ok/{id}", failRoute = "/zbxtest/fail";
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "dotnet-apps", [], request => request with
        {
            Templates = [new ZabbixHostTemplateRequest { TemplateId = template }, new ZabbixHostTemplateRequest { TemplateId = aspNetCore[ZabbixTemplateChecks.Active] }],
            Macros =
            [
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.APP.DISCOVERY.INTERVAL}", Value = "1s" },
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.METRICS.INTERVAL}", Value = "1s" },
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.INFO.INTERVAL}", Value = "1s" },
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.APP.MATCHES}", Value = "^" + Regex.Escape(application) + "$" },
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.THREADPOOL.QUEUE.MAX}", Value = "-1" },
                new ZabbixHostMacroRequest { Macro = "{$ASPNETCORE.ROUTE.MATCHES}", Value = "^/zbxtest/" },
                new ZabbixHostMacroRequest { Macro = "{$ASPNETCORE.REQUEST.DURATION.MAX}", Value = "0" },
                new ZabbixHostMacroRequest { Macro = "{$ASPNETCORE.REQUEST.DURATION.MAX:\"" + application + ":" + okRoute + "\"}", Value = "1000" },
            ],
        });

        // The test process serves the two routes through Kestrel, and a loop asks them until the end: ten requests a second.
        WebApplicationBuilder web = WebApplication.CreateSlimBuilder();
        web.WebHost.UseUrls("http://127.0.0.1:0");
        web.Logging.ClearProviders();
        await using WebApplication server = web.Build();
        server.MapGet(okRoute, (string id) => "order " + id);
        server.MapGet(failRoute, () => Results.StatusCode(500));
        await server.StartAsync(Ct);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var client = new HttpClient { BaseAddress = new Uri(server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()) };
        Task requests = Task.Run(async () =>
        {
            for (int i = 0; !stopping.IsCancellationRequested; i++)
            {
                try
                {
                    using HttpResponseMessage response = await client.GetAsync(new Uri(i % 5 == 4 ? failRoute : "/zbxtest/ok/" + i, UriKind.Relative), stopping.Token);
                    await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, stopping.Token);
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested)
                {
                    return;
                }
            }
        }, Ct);

        // An observable counter: the agent starts listening to its own process when the metrics are first asked for, and a
        // callback says its total whenever an interval closes, so no measurement falls before the listener.
        using Meter meter = new(meterName);
        meter.CreateObservableCounter("zbxtest.dotnet.sold",
            () => new Measurement<long>(3, new KeyValuePair<string, object?>("colour", "dark,blue"), new KeyValuePair<string, object?>("app", application)));
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("zbx")
            .AddServerActive(new DnsEndPoint(trapper.Host, trapper.Port))
            .AddDotNetApplications(application)
            .ConfigureDotNetApplications(dotnet =>
            {
                dotnet.MeterNames.Add(meterName);
                dotnet.Meters.Interval = TimeSpan.FromSeconds(1);
            })
            .Configure(o =>
            {
                o.HostName = host.Host;
                o.RefreshInterval = TimeSpan.FromSeconds(2);
                o.HeartbeatInterval = TimeSpan.Zero;
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
            }));
        try
        {
            // Discovery gives the test process the prototypes a .NET 9 or later application gets, on either of the suite's
            // runtimes: the overrides leave out the variants that read cpu-usage and time-in-gc.
            // The ASP.NET Core template gives the process its items and each test route its own, the route's braces as they are.
            List<string> expected = [.. DotNetTemplate.For(application, own.Info.RuntimeVersion).Select(item => DotNetTemplate.Discovered(item.Key, application))
                .Concat([DotNetTemplate.Discovered(gone, application), $"zbxtest.dotnet.sold[{application}]", $"zbxtest.dotnet.none[{application}]"])
                .Concat(AspNetCoreTemplate.Applications.Items.Select(item => AspNetCoreTemplate.Discovered(item.Key, application)))
                .Concat(new[] { okRoute, failRoute }.SelectMany(route => AspNetCoreTemplate.Routes.Items.Select(item => AspNetCoreTemplate.Discovered(item.Key, application, route))))
                .Order(StringComparer.Ordinal)];
            async Task<Dictionary<string, ulong>> DiscoveredAsync()
            {
                JsonElement rows = await scope.Server.RpcAsync("item.get", new { hostids = new[] { host.HostId }, filter = new { flags = 4 }, output = new[] { "itemid", "key_" } });
                return rows.EnumerateArray().ToDictionary(row => row.GetProperty("key_").GetString()!, row => ulong.Parse(row.GetProperty("itemid").GetString()!, CultureInfo.InvariantCulture), StringComparer.Ordinal);
            }
            Dictionary<string, ulong> items = [];
            try
            {
                items = await LiveApi.EventuallyAsync(async () => await DiscoveredAsync() is { } found && found.Count >= expected.Count ? found : null, "the discovery rule to create the test process's items");
            }
            catch (Xunit.Sdk.FailException)
            {
                // Short of items: the comparison below names the missing ones, and the rule's state says why.
                items = await DiscoveredAsync();
                JsonElement rules = await scope.Server.RpcAsync("discoveryrule.get", new { hostids = new[] { host.HostId }, output = new[] { "key_", "state", "error" } });
                Assert.Fail($"the discovery rule created {items.Count} of {expected.Count} items; missing: {string.Join(", ", expected.Except(items.Keys))}; the rule: {rules.GetRawText()}");
            }
            Assert.Equal(expected, items.Keys.Order(StringComparer.Ordinal));

            string Item(string key) => DotNetTemplate.Discovered(key, application);
            async Task<string> FirstAsync(string key, ZabbixItemValueType type)
                => (await LiveFixtures.HistoryAsync(scope.Server, new LiveFixtures.LiveItem(key, type, items[key]), 1))[^1].Value!;

            Assert.True(long.Parse(await FirstAsync(Item(DotNetTemplate.Key("dotnet.process.memory.working_set")), ZabbixItemValueType.Unsigned), CultureInfo.InvariantCulture) > 1_000_000);
            Assert.True(long.Parse(await FirstAsync(Item(DotNetTemplate.Key("dotnet.gc.last_collection.heap.size")), ZabbixItemValueType.Unsigned), CultureInfo.InvariantCulture) > 0);
            Assert.True(double.Parse(await FirstAsync(Item(DotNetTemplate.Key("dotnet.gc.collections.rate", "gen0")), ZabbixItemValueType.Float), CultureInfo.InvariantCulture) >= 0);
            Assert.True(double.Parse(await FirstAsync(Item(DotNetTemplate.Key("dotnet.process.cpu.time.pct")), ZabbixItemValueType.Float), CultureInfo.InvariantCulture) >= 0);
            Assert.True(long.Parse(await FirstAsync(Item(DotNetTemplate.Key("dotnet.thread_pool.thread.count")), ZabbixItemValueType.Unsigned), CultureInfo.InvariantCulture) >= 0);
            Assert.True(long.Parse(await FirstAsync(Item(DotNetTemplate.Key("dotnet.app.uptime")), ZabbixItemValueType.Unsigned), CultureInfo.InvariantCulture) > 0);
            Assert.StartsWith(System.Environment.Version.Major + ".", await FirstAsync(Item(DotNetTemplate.Key("dotnet.app.runtime")), ZabbixItemValueType.Character), StringComparison.Ordinal);
            Assert.True(await FirstAsync(Item(DotNetTemplate.Key("dotnet.app.gc.server")), ZabbixItemValueType.Unsigned) is "0" or "1");
            Assert.Equal("1", await FirstAsync(Item(DotNetTemplate.RunningKey), ZabbixItemValueType.Unsigned));
            Assert.Equal("0", await FirstAsync(Item(gone), ZabbixItemValueType.Unsigned));
            Assert.Equal("3", await FirstAsync($"zbxtest.dotnet.sold[{application}]", ZabbixItemValueType.Unsigned));

            ulong none = items[$"zbxtest.dotnet.none[{application}]"];
            JsonElement noneState = (await scope.Server.RpcAsync("item.get", new { itemids = new[] { none }, output = new[] { "state", "error" } }))[0];
            IReadOnlyList<ZabbixHistoryRecord> noneValues = await scope.Server.History.ListAsync(new ZabbixHistoryGetParameters { ValueType = ZabbixItemValueType.Float, ItemIds = [none] }, Ct);
            Assert.Equal(("0", ""), (noneState.GetProperty("state").GetString(), noneState.GetProperty("error").GetString()));   // discarded: supported, no value
            Assert.Empty(noneValues);

            // The starvation trigger, whose threshold the host's macro set below any queue, goes to PROBLEM and raises its problem.
            await ProblemAsync(scope, host, application + ": Thread pool starvation suspected");

            // The ASP.NET Core items: each route's requests, the failing one's 5xx responses and none on the other, a duration,
            // and Kestrel's connections.
            string Route(string key, string route) => AspNetCoreTemplate.Discovered(key, application, route);
            async Task<double[]> ValuesAsync(string key, int count)
                => [.. (await LiveFixtures.HistoryAsync(scope.Server, new LiveFixtures.LiveItem(key, ZabbixItemValueType.Float, items[key]), count)).Select(record => double.Parse(record.Value!, CultureInfo.InvariantCulture))];
            string requestsKey = AspNetCoreTemplate.Routes.Items.Single(item => item.Id == "item:route.requests").Key;
            string errorsKey = AspNetCoreTemplate.Routes.Items.Single(item => item.Id == "item:route.5xx").Key;
            Assert.Contains(await ValuesAsync(Route(requestsKey, okRoute), 3), value => value > 0);
            Assert.Contains(await ValuesAsync(Route(requestsKey, failRoute), 3), value => value > 0);
            Assert.Contains(await ValuesAsync(Route(errorsKey, failRoute), 3), value => value > 0);
            Assert.All(await ValuesAsync(Route(errorsKey, okRoute), 3), value => Assert.Equal(0, value));
            Assert.True((await ValuesAsync(Route(AspNetCoreTemplate.Routes.Items.Single(item => item.Id == "item:route.p95").Key, okRoute), 1))[^1] > 0);
            Assert.True((await ValuesAsync(AspNetCoreTemplate.Discovered(AspNetCoreTemplate.Key("kestrel.active_connections"), application), 1))[^1] >= 0);

            // The failing route's share of 5xx responses, and the application's slow responses at the host's threshold of 0, raise
            // their problems; the route with braces keeps its own threshold, which its macro's context names, and stays OK.
            await ProblemAsync(scope, host, application + ": " + failRoute + ": High share of 5xx responses");
            await ProblemAsync(scope, host, application + ": Slow HTTP responses");
            await ProblemAsync(scope, host, application + ": " + failRoute + ": Slow responses");
            JsonElement braced = (await scope.Server.RpcAsync("trigger.get", new { hostids = new[] { host.HostId }, filter = new { description = application + ": " + okRoute + ": Slow responses" }, output = new[] { "value", "state", "error" } }))[0];
            Assert.Equal(("0", "0", ""), (braced.GetProperty("value").GetString(), braced.GetProperty("state").GetString(), braced.GetProperty("error").GetString()));
        }
        finally
        {
            await stopping.CancelAsync();
            await requests;
            await app.ShutdownAsync();
        }
    }

    // The trigger of that name on the host goes to PROBLEM and raises its problem.
    private static Task ProblemAsync(LiveScope scope, LiveFixtures.LiveHost host, string name)
        => LiveApi.EventuallyAsync(async () =>
        {
            JsonElement triggers = await scope.Server.RpcAsync("trigger.get", new { hostids = new[] { host.HostId }, filter = new { description = name }, output = new[] { "triggerid", "value" } });
            if (triggers.GetArrayLength() != 1 || triggers[0].GetProperty("value").GetString() != "1") return null;
            JsonElement problems = await scope.Server.RpcAsync("problem.get", new { objectids = new[] { triggers[0].GetProperty("triggerid").GetString() }, output = new[] { "eventid" } });
            return problems.GetArrayLength() > 0 ? new[] { problems } : null;
        }, $"the trigger '{name}' to raise its problem");

    // The rules of Rules(), as configuration.importcompare takes them.
    private static readonly Dictionary<string, object> RawRules = new()
    {
        ["template_groups"] = new { createMissing = true },
        ["templates"] = new { createMissing = true, updateExisting = true },
        ["items"] = new { createMissing = true, updateExisting = true, deleteMissing = true },
        ["discoveryRules"] = new { createMissing = true, updateExisting = true, deleteMissing = true },
        ["triggers"] = new { createMissing = true, updateExisting = true, deleteMissing = true },
        ["graphs"] = new { createMissing = true, updateExisting = true, deleteMissing = true },
        ["valueMaps"] = new { createMissing = true, updateExisting = true, deleteMissing = true },
        ["templateDashboards"] = new { createMissing = true, updateExisting = true, deleteMissing = true },
    };

    // Each place an import of the file would change what the server holds: configuration.importcompare's added and removed
    // entities, and the fields where an updated one's before and after differ, its nested changes walked too. Nothing
    // differs: [].
    private static List<string> Differences(JsonElement changes, string path)
    {
        List<string> found = [];
        if (changes.ValueKind != JsonValueKind.Object) return found;
        foreach (JsonProperty kind in changes.EnumerateObject())
        {
            if (kind.Name is "before" or "after") continue;
            string at = path + "/" + kind.Name;
            foreach (JsonProperty set in kind.Value.EnumerateObject())
            {
                foreach (JsonElement change in set.Value.EnumerateArray())
                {
                    if (set.Name != "updated")
                    {
                        found.Add($"{at}: {set.Name} {change.GetRawText()}");
                        continue;
                    }
                    if (change.TryGetProperty("before", out JsonElement before) && change.TryGetProperty("after", out JsonElement after)) Compare(before, after, at, found);
                    found.AddRange(Differences(change, at));
                }
            }
        }
        return found;
    }

    private static void Compare(JsonElement server, JsonElement file, string path, List<string> found)
    {
        if (server.ValueKind == JsonValueKind.Object && file.ValueKind == JsonValueKind.Object)
        {
            foreach (string name in server.EnumerateObject().Select(field => field.Name).Union(file.EnumerateObject().Select(field => field.Name)).Order(StringComparer.Ordinal))
            {
                if (!server.TryGetProperty(name, out JsonElement held)) found.Add($"{path}/{name}: only in the file, {file.GetProperty(name).GetRawText()}");
                else if (!file.TryGetProperty(name, out JsonElement given)) found.Add($"{path}/{name}: only on the server, {held.GetRawText()}");
                else Compare(held, given, path + "/" + name, found);
            }
        }
        else if (server.ValueKind == JsonValueKind.Array && file.ValueKind == JsonValueKind.Array && server.GetArrayLength() == file.GetArrayLength())
        {
            for (int i = 0; i < server.GetArrayLength(); i++) Compare(server[i], file[i], path + "/" + i.ToString(CultureInfo.InvariantCulture), found);
        }
        else if (server.GetRawText() != file.GetRawText())
        {
            found.Add($"{path}: {server.GetRawText()} on the server, {file.GetRawText()} in the file");
        }
    }

    // What the import creates, updates and deletes: the template's whole content, the groups only created.
    private static ZabbixConfigurationImportRuleRequest Rules() => new()
    {
        TemplateGroups = new() { CreateMissing = true },
        Templates = new() { CreateMissing = true, UpdateExisting = true },
        Items = new() { CreateMissing = true, UpdateExisting = true, DeleteMissing = true },
        DiscoveryRules = new() { CreateMissing = true, UpdateExisting = true, DeleteMissing = true },
        Triggers = new() { CreateMissing = true, UpdateExisting = true, DeleteMissing = true },
        Graphs = new() { CreateMissing = true, UpdateExisting = true, DeleteMissing = true },
        ValueMaps = new() { CreateMissing = true, UpdateExisting = true, DeleteMissing = true },
        TemplateDashboards = new() { CreateMissing = true, UpdateExisting = true, DeleteMissing = true },
    };

    // A dependent item prototype of the metrics on the template's rule, its value taken by a JSONPath; a path that finds
    // nothing discards the value.
    private static async Task DependentAsync(LiveScope scope, ulong template, ulong rule, ulong master, string key, ZabbixItemValueType type, string path)
    {
        string json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["hostid"] = template.ToString(CultureInfo.InvariantCulture),
            ["ruleid"] = rule.ToString(CultureInfo.InvariantCulture),
            ["name"] = DotNetTemplate.App + ": " + key,
            ["key_"] = key + "[" + DotNetTemplate.App + "]",
            ["type"] = (int)ZabbixItemType.Dependent,
            ["master_itemid"] = master.ToString(CultureInfo.InvariantCulture),
            ["value_type"] = (int)type,
            ["preprocessing"] = new[] { new Dictionary<string, object> { ["type"] = 12, ["params"] = path, ["error_handler"] = 1, ["error_handler_params"] = "" } },
        });
        await scope.Server.RpcJsonAsync("itemprototype.create", json);
    }
}
