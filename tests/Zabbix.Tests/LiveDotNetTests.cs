// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Community.Zabbix.DotNet;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix.Tests;

/// <summary>
/// The ".NET applications by SDK agent" templates against every live server (docs/adr/0016-dotnet-application-monitoring.md,
/// §4): both committed files import as they are and compare back unchanged, and an active agent in the test process, linked
/// through the active template, has its own process discovered with the items the overrides give a .NET 10 application, the
/// masters' values reaching the dependent items through their JSONPaths and scripts, <c>dotnet.app.running</c> answering 1 for
/// the application and 0 for a name it doesn't know, and a trigger firing. Two prototypes the test adds prove the JSONPaths
/// further: a filter on a substituted macro with a comma in the tag's value, and a path that finds nothing, discarded so its
/// item stays supported.
/// </summary>
public sealed class LiveDotNetTests
{
    private static readonly DotNetTemplateChecks[] Both = [DotNetTemplateChecks.Passive, DotNetTemplateChecks.Active];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task The_templates_import_unchanged_and_the_active_one_reads_the_test_process_and_fires_a_trigger(string version)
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
        Dictionary<DotNetTemplateChecks, ulong> templates = [];
        List<string> conversion = version == "7.0" ? [] :
        [
            .. DotNetTemplate.Overrides.SelectMany((over, i) => over.Operations.Select((operation, j) => (operation.Object, Path: $"/templates/discovery_rules/overrides/{i}/operations/{j}/operationobject")))
                .Where(operation => operation.Object == "ITEM_PROTOTYPE").Select(operation => operation.Path + ": only in the file, \"ITEM_PROTOTYPE\""),
        ];
        foreach (DotNetTemplateChecks checks in Both)
        {
            string source = await File.ReadAllTextAsync(Path.Combine(Repository.Root, DotNetTemplate.Folder, DotNetTemplate.FileName(checks)), Ct);
            await scope.Server.Configuration.ImportAsync(new ZabbixConfigurationImportRequest { Format = "yaml", Source = source, Rules = Rules() }, Ct);
            templates[checks] = (await scope.Server.RpcAsync("template.get", new { filter = new { host = new[] { DotNetTemplate.Name(checks) } }, output = new[] { "templateid" } }))[0].GetProperty("templateid").GetString() is { } id
                ? ulong.Parse(id, CultureInfo.InvariantCulture)
                : throw new InvalidOperationException($"no template {DotNetTemplate.Name(checks)} after its import");
            scope.Delete("template", [templates[checks]]);                                  // the scope deletes it last, after the host
            JsonElement comparison = await scope.Server.RpcJsonAsync("configuration.importcompare", JsonSerializer.Serialize(new Dictionary<string, object> { ["format"] = "yaml", ["source"] = source, ["rules"] = RawRules }));
            Assert.Equal(conversion, Differences(comparison, string.Empty));
        }

        // The test's own prototypes on the active template's rule: a State of a name no application holds, a filter on a
        // substituted macro with a comma in the tag's value, and a path that finds nothing.
        ulong template = templates[DotNetTemplateChecks.Active];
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

        // A host on the active template, its intervals short, its discovery limited to the test process, and the starvation
        // trigger's threshold below any queue, so it fires at its first value.
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "dotnet-apps", [], request => request with
        {
            Templates = [new ZabbixHostTemplateRequest { TemplateId = template }],
            Macros =
            [
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.APP.DISCOVERY.INTERVAL}", Value = "1s" },
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.METRICS.INTERVAL}", Value = "1s" },
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.INFO.INTERVAL}", Value = "1s" },
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.APP.MATCHES}", Value = "^" + Regex.Escape(application) + "$" },
                new ZabbixHostMacroRequest { Macro = "{$DOTNET.THREADPOOL.QUEUE.MAX}", Value = "-1" },
            ],
        });

        // An observable counter: the agent starts listening to its own process when the metrics are first asked for, and a
        // callback says its total whenever an interval closes, so no measurement falls before the listener.
        using Meter meter = new(meterName);
        meter.CreateObservableCounter("zbxtest.dotnet.sold",
            () => new Measurement<long>(3, new KeyValuePair<string, object?>("colour", "dark,blue"), new KeyValuePair<string, object?>("app", application)));
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("zbx")
            .AddServer(new DnsEndPoint(trapper.Host, trapper.Port))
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
            // Discovery gives the test process the prototypes a .NET 10 application gets: the overrides leave out the variants
            // that read cpu-usage and time-in-gc.
            List<string> expected = [.. DotNetTemplate.For(application, own.Info.RuntimeVersion).Select(item => DotNetTemplate.Discovered(item.Key, application))
                .Concat([DotNetTemplate.Discovered(gone, application), $"zbxtest.dotnet.sold[{application}]", $"zbxtest.dotnet.none[{application}]"]).Order(StringComparer.Ordinal)];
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
            Assert.StartsWith("10.", await FirstAsync(Item(DotNetTemplate.Key("dotnet.app.runtime")), ZabbixItemValueType.Character), StringComparison.Ordinal);
            Assert.True(await FirstAsync(Item(DotNetTemplate.Key("dotnet.app.gc.server")), ZabbixItemValueType.Unsigned) is "0" or "1");
            Assert.Equal("1", await FirstAsync(Item(DotNetTemplate.RunningKey), ZabbixItemValueType.Unsigned));
            Assert.Equal("0", await FirstAsync(Item(gone), ZabbixItemValueType.Unsigned));
            Assert.Equal("3", await FirstAsync($"zbxtest.dotnet.sold[{application}]", ZabbixItemValueType.Unsigned));

            ulong none = items[$"zbxtest.dotnet.none[{application}]"];
            JsonElement noneState = (await scope.Server.RpcAsync("item.get", new { itemids = new[] { none }, output = new[] { "state", "error" } }))[0];
            IReadOnlyList<ZabbixHistoryRecord> noneValues = await scope.Server.History.GetAsync(new ZabbixHistoryGetParameters { ValueType = ZabbixItemValueType.Float, ItemIds = [none] }, Ct);
            Assert.Equal(("0", ""), (noneState.GetProperty("state").GetString(), noneState.GetProperty("error").GetString()));   // discarded: supported, no value
            Assert.Empty(noneValues);

            // The starvation trigger, whose threshold the host's macro set below any queue, goes to PROBLEM and raises its problem.
            string starvation = application + ": Thread pool starvation suspected";
            await LiveApi.EventuallyAsync(async () =>
            {
                JsonElement triggers = await scope.Server.RpcAsync("trigger.get", new { hostids = new[] { host.HostId }, filter = new { description = starvation }, output = new[] { "triggerid", "value" } });
                if (triggers.GetArrayLength() != 1 || triggers[0].GetProperty("value").GetString() != "1") return null;
                JsonElement problems = await scope.Server.RpcAsync("problem.get", new { objectids = new[] { triggers[0].GetProperty("triggerid").GetString() }, output = new[] { "eventid" } });
                return problems.GetArrayLength() > 0 ? new[] { problems } : null;
            }, $"the trigger '{starvation}' to raise its problem");
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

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
