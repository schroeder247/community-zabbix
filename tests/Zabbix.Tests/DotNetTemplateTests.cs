// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.RegularExpressions;
using Community.Zabbix.DotNet;

namespace Community.Zabbix.Tests;

/// <summary>
/// The ".NET applications by SDK agent" templates (docs/adr/0016-dotnet-application-monitoring.md, §4) against their
/// generator and the package: the committed files are what <see cref="DotNetTemplate"/> writes; every uuid is one Zabbix's
/// API takes; every prototype is named for its application and tagged; every path finds its value in the JSON the package
/// writes for each runtime the overrides give it; the State item's key answers what its trigger reads; every macro,
/// key, graph and widget a template names is one it holds; and the description and the vendor carry the notice and the
/// SDK's version. The live tests import the files into each lab version.
/// </summary>
/// <remarks>
/// <c>tools/regenerate-templates.sh</c> runs the file test with <c>ZABBIX_WRITE_TEMPLATES=1</c>, which writes the files
/// first: a change to the generator is reviewed as the diff of <c>templates/</c>.
/// </remarks>
// Reads only the repository and the package: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed partial class DotNetTemplateTests
{
    private const string Application = "orders-api";

    [Theory]
    [InlineData("passive")]
    [InlineData("active")]
    public void The_committed_template_is_the_generator_s(string checks)
    {
        ZabbixTemplateChecks which = Checks(checks);
        string path = Path.Combine(Repository.Root, DotNetTemplate.Folder, DotNetTemplate.FileName(which));
        string generated = DotNetTemplate.Yaml(which, ZabbixTemplateWriter.SdkVersion(), ZabbixTemplateWriter.Notice());
        if (Environment.GetEnvironmentVariable("ZABBIX_WRITE_TEMPLATES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, generated);
        }

        Assert.True(File.Exists(path) && File.ReadAllText(path) == generated,
            $"{DotNetTemplate.Folder}/{DotNetTemplate.FileName(which)} isn't what tests/Zabbix.Tests/DotNetTemplate.cs writes: run tools/regenerate-templates.sh and review the diff.");
    }

    [Fact]
    public void Every_uuid_is_one_the_API_takes_and_none_repeats_across_the_templates()
    {
        List<string> uuids = [.. Both().SelectMany(text => Uuid().Matches(text).Select(match => match.Groups[1].Value)).Where(uuid => uuid != ZabbixTemplateWriter.GroupUuid)];

        // CApiInputValidator::validateUuid: 32 hexadecimal digits, the version nibble 4, the variant bits 10.
        Assert.All(uuids, uuid => Assert.Matches("^[0-9a-f]{12}4[0-9a-f]{3}[89ab][0-9a-f]{15}$", uuid));
        Assert.Equal(uuids.Count, uuids.Distinct(StringComparer.Ordinal).Count());
        Assert.True(uuids.Count > 60, $"only {uuids.Count} uuids");
    }

    [Fact]
    public void Every_prototype_is_named_for_its_application_keyed_by_it_and_tagged_and_the_two_templates_differ_only_in_their_checks()
    {
        List<string> keys = [.. DotNetTemplate.Items.Select(item => item.Key)];
        string[] texts = Both();

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(DotNetTemplate.Items, item =>
        {
            ZabbixItemKey key = ZabbixItemKey.Parse(item.Key);
            Assert.Equal(DotNetTemplate.App, key[0]);
            Assert.False(string.IsNullOrWhiteSpace(item.Component), item.Key);
            Assert.False(string.IsNullOrWhiteSpace(item.Description), item.Key);
            Assert.All(item.Triggers, trigger => Assert.StartsWith(DotNetTemplate.App + ": ", trigger.Name, StringComparison.Ordinal));
        });
        Assert.All(DotNetTemplate.Graphs, graph => Assert.StartsWith(DotNetTemplate.App + ": ", graph.Name, StringComparison.Ordinal));
        Assert.Equal(Normalized(texts[0], ZabbixTemplateChecks.Passive), Normalized(texts[1], ZabbixTemplateChecks.Active));
    }

    [Theory]
    [InlineData("10.0.14")]
    [InlineData("8.0.11")]
    [InlineData("7.0.20")]
    [InlineData("6.0.36")]
    public async Task Each_path_finds_its_value_in_the_package_s_JSON_for_each_runtime_the_overrides_give_it(string runtime)
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, runtime, serviceName: Application);
        FakeSession session = await harness.AttachAsync($"dotnet.app.metrics[{Application}]");
        session.Push(Events(DotNetTemplate.Major(runtime)));

        JsonElement metrics = DotNetTesting.Json((await harness.AskAsync($"dotnet.app.metrics[{Application}]")).Value!);
        JsonElement info = DotNetTesting.Json((await harness.AskAsync($"dotnet.app.info[{Application}]")).Value!);
        IReadOnlyList<ZabbixTemplateItem> given = DotNetTemplate.For(Application, runtime);
        int major = DotNetTemplate.Major(runtime);

        Assert.Equal(DotNetTemplate.Items.Where(item => item.FirstMajor <= major && major <= item.LastMajor).Select(item => item.Key), given.Select(item => item.Key));
        foreach (ZabbixTemplateItem item in given.Where(item => item.Master == DotNetTemplate.MetricsKey))
        {
            if (item.Path is DotNetTemplateMetric metric) Assert.True(metric.Find(metrics) is not null, $"{item.Key}: {metric.Text} finds nothing in {runtime}'s JSON");
            else Assert.True(new DotNetTemplateMetric("dotnet.process.cpu.time", DotNetTemplateSeries.Sum).Find(metrics) is not null && new DotNetTemplateMetric(ZabbixDotNetCounterMap.ProcessorCountInstrument).Find(metrics) is > 0, $"{item.Key}: no CPU time or processor count");
        }
        foreach (ZabbixTemplateItem item in given.Where(item => item.Master == DotNetTemplate.InfoKey))
        {
            string path = item.Steps[0].Parameters[0];
            Assert.True(Member(info, path) is { ValueKind: not JsonValueKind.Null }, $"{item.Key}: {path} finds nothing in {runtime}'s information");
        }
    }

    [Fact]
    public async Task The_discovery_rows_carry_the_macros_the_template_reads()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, "8.0.11", serviceName: Application);

        ZabbixDiscovery rows = ZabbixDiscovery.Parse((await harness.AskAsync(ZabbixDotNetKeys.Discovery)).Value!);

        IReadOnlyDictionary<string, string> row = rows.Single(found => found[DotNetTemplate.App] == Application);
        Assert.Equal(("1234", "8.0.11"), (row["{#DOTNET.PID}"], row[DotNetTemplate.Runtime]));
    }

    [Fact]
    public async Task The_State_item_s_key_answers_1_while_an_application_runs_and_0_once_it_has_exited_or_is_unknown()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint endpoint = harness.Process(1234, serviceName: Application);
        FakeSession session = await harness.AttachAsync($"dotnet.app.metrics[{Application}]");
        string state = DotNetTemplate.Discovered(DotNetTemplate.RunningKey, Application);
        ZabbixTemplateItem item = DotNetTemplate.Items.Single(found => found.Key == DotNetTemplate.RunningKey);

        ZabbixAgentAnswer running = await harness.AskAsync(state);
        harness.Probe.Live(endpoint, ZabbixDotNetLiveness.Exited);
        harness.Endpoints.Remove(endpoint);
        session.End();
        await harness.Logs.EventAsync(logged => logged.Id.Id == 8101);
        ZabbixAgentAnswer exited = await harness.AskAsync(state);
        ZabbixAgentAnswer unknown = await harness.AskAsync(DotNetTemplate.Discovered(DotNetTemplate.RunningKey, "billing"));

        Assert.Equal(("1", "0", "0"), (running.Value, exited.Value, unknown.Value));
        Assert.Equal(ZabbixTemplateItemKind.Agent, item.Kind);
        Assert.Equal("max(/T/" + DotNetTemplate.RunningKey + ",{$DOTNET.APP.DOWN.TIME:\"" + DotNetTemplate.App + "\"})=0", Assert.Single(item.Triggers).Expression);
    }

    [Fact]
    public void A_second_instance_gets_no_not_running_problem_and_each_runtime_its_own_GC_pause_trigger()
    {
        static bool Gets(string name, bool discovered, string application, string runtime) => DotNetTemplate.Discovers("TRIGGER_PROTOTYPE", name, discovered, application, runtime);
        ZabbixTemplateTrigger[] triggers = [.. DotNetTemplate.Items.SelectMany(item => item.Triggers)];
        ZabbixTemplateTrigger down = triggers.Single(trigger => trigger.Id == "trigger:not-running");
        ZabbixTemplateTrigger pause = triggers.Single(trigger => trigger.Id == "trigger:gc.pause");
        ZabbixTemplateTrigger timeInGc = triggers.Single(trigger => trigger.Id == "trigger:gc.pause.time-in-gc");

        Assert.True(Gets(down.Name, down.Discovered, Application, "10.0.14"));
        Assert.False(Gets(down.Name, down.Discovered, Application + "@1234", "10.0.14"));
        Assert.False(Gets(down.Name, down.Discovered, Application + "@1234.2", "10.0.14"));
        Assert.Equal((true, false), (Gets(pause.Name, pause.Discovered, Application, "8.0.11"), Gets(timeInGc.Name, timeInGc.Discovered, Application, "8.0.11")));
        Assert.Equal((false, true), (Gets(pause.Name, pause.Discovered, Application, "7.0.20"), Gets(timeInGc.Name, timeInGc.Discovered, Application, "7.0.20")));
    }

    [Fact]
    public void The_application_s_health_is_an_item_of_the_template_with_its_trigger_and_its_checks_a_rule_of_their_own()
    {
        ZabbixTemplateItem health = DotNetTemplate.HealthItem;
        ZabbixTemplateTrigger trigger = Assert.Single(health.Triggers);

        Assert.Equal("dotnet.health.status", health.Key);
        Assert.Equal(ZabbixTemplateItemKind.Agent, health.Kind);
        Assert.Equal("last(/T/dotnet.health.status)<2", trigger.Expression);                 // degraded or unhealthy
        Assert.Equal("dotnet.health.discovery", DotNetTemplate.HealthRule.Key);
        Assert.Equal(["dotnet.health.duration[{#NAME}]", "dotnet.health.status[{#NAME}]"], DotNetTemplate.HealthRule.Items.Select(item => item.Key).Order(StringComparer.Ordinal));
        Assert.All(DotNetTemplate.HealthRule.Items, item => Assert.Equal("{#NAME}", ZabbixItemKey.Parse(item.Key)[0]));
        foreach (string text in Both())
        {
            Assert.Contains("\n      items:\n", text, StringComparison.Ordinal);
            Assert.Contains("key: dotnet.health.status\n", text, StringComparison.Ordinal);
            Assert.Contains("key: dotnet.health.discovery\n", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_macro_key_graph_and_widget_a_template_names_is_one_it_holds()
    {
        HashSet<string> keys = [.. DotNetTemplate.Items.Select(item => item.Key)];
        List<string> named = [.. DotNetTemplate.Items.SelectMany(item => (string?[])[item.Key, item.Delay, item.Formula, item.Master])
            .Concat(DotNetTemplate.Items.SelectMany(item => item.Triggers).SelectMany(trigger => (string?[])[trigger.Expression, trigger.EventName, trigger.Name]))
            .Concat(["{$DOTNET.APP.DISCOVERY.INTERVAL}", "{$DOTNET.APP.MATCHES}", "{$DOTNET.APP.NOT_MATCHES}", "{$DOTNET.APP.LOST.DELETE}"])
            .OfType<string>()];
        HashSet<string> used = [.. named.SelectMany(text => Macro().Matches(text).Select(match => "{$" + match.Groups[1].Value + "}"))];

        Assert.Equal(DotNetTemplate.Macros.Select(macro => macro.Name).Order(StringComparer.Ordinal), used.Order(StringComparer.Ordinal));
        // A pattern that starts with "@" names a global regular expression (7.0, "Regular expressions"), which no server has.
        Assert.All(DotNetTemplate.Overrides.SelectMany(over => over.Operations.Select(operation => operation.Pattern).Prepend(over.Pattern)), pattern => Assert.False(pattern.StartsWith('@'), pattern));
        Assert.All(DotNetTemplate.Items.Where(item => item.Master is not null), item => Assert.Equal(ZabbixTemplateItemKind.Agent, DotNetTemplate.Items.Single(master => master.Key == item.Master).Kind));
        Assert.All(DotNetTemplate.Items.SelectMany(item => item.Triggers).SelectMany(trigger => TemplateKey().Matches(trigger.Expression)), match => Assert.Contains(match.Groups[1].Value, keys));
        Assert.All(DotNetTemplate.Items.Where(item => item.Formula is not null), item => Assert.Contains(CalculatedKey().Match(item.Formula!).Groups[1].Value, keys));
        Assert.All(DotNetTemplate.Graphs.SelectMany(graph => graph.Items), entry => Assert.Contains(entry.Key, keys));
        Assert.All(DotNetTemplate.OverviewGraphs, graph => Assert.Contains(DotNetTemplate.Items, item => Regex.IsMatch(DotNetTemplate.App + ": " + item.Name, "^" + Regex.Escape(graph.Pattern).Replace(@"\*", ".*", StringComparison.Ordinal) + "$")));
        foreach (string text in Both())
            Assert.All(DotNetTemplate.Graphs, graph => Assert.Contains("name: '" + graph.Name + "'", text, StringComparison.Ordinal));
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

    [Theory]
    [InlineData("Templates/Applications", "Templates/Applications")]
    [InlineData("DISCARD_VALUE", "DISCARD_VALUE")]
    [InlineData("1m", "1m")]
    [InlineData("FF465C", "FF465C")]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.1")]
    [InlineData("", "''")]
    [InlineData("0", "'0'")]
    [InlineData("7.0", "'7.0'")]
    [InlineData("009600", "'009600'")]
    [InlineData("YES", "'YES'")]
    [InlineData("y", "'y'")]
    [InlineData("%", "'%'")]
    [InlineData("*: Working set", "'*: Working set'")]
    [InlineData("{#DOTNET.APP}", "'{#DOTNET.APP}'")]
    [InlineData("$.instruments['x'].series[0].value", "'$.instruments[''x''].series[0].value'")]
    public void A_string_is_quoted_where_Symfony_s_dumper_quotes_it(string value, string scalar)
        => Assert.Equal(scalar, ZabbixTemplateYaml.Scalar(value));

    [Fact]
    public void A_list_s_items_sit_two_spaces_in_with_their_first_entry_on_the_dash_and_a_multi_line_string_is_a_literal_block()
    {
        var document = new YamlMap
        {
            {
                "steps", new object[]
                {
                    new YamlMap { { "type", "JAVASCRIPT" }, { "parameters", new object[] { "var a = 1;\n\nreturn a;" } } },
                    new YamlMap { { "type", "CHANGE_PER_SECOND" }, { "parameters", new object[] { string.Empty } }, { "empty", Array.Empty<object>() }, { "none", null } },
                }
            },
            { "description", "one\ntwo" },
        };

        Assert.Equal(
            """
            # a comment
            steps:
              - type: JAVASCRIPT
                parameters:
                  - |-
                    var a = 1;

                    return a;
              - type: CHANGE_PER_SECOND
                parameters:
                  - ''
            description: |-
              one
              two

            """.Replace("\r\n", "\n", StringComparison.Ordinal),
            ZabbixTemplateYaml.Write(["a comment"], document));
    }

    private static ZabbixTemplateChecks Checks(string checks) => checks == "active" ? ZabbixTemplateChecks.Active : ZabbixTemplateChecks.Passive;

    private static string[] Both()
    {
        string version = ZabbixTemplateWriter.SdkVersion();
        string notice = ZabbixTemplateWriter.Notice();
        return [DotNetTemplate.Yaml(ZabbixTemplateChecks.Passive, version, notice), DotNetTemplate.Yaml(ZabbixTemplateChecks.Active, version, notice)];
    }

    // The text with its template's name, its active checks' type and its uuids written alike.
    private static string Normalized(string text, ZabbixTemplateChecks checks)
        => ActiveType().Replace(Uuid().Replace(text.Replace(DotNetTemplate.Name(checks), "<template>", StringComparison.Ordinal), "uuid: <uuid>"), string.Empty);

    private static JsonElement? Member(JsonElement root, string path)
    {
        JsonElement at = root;
        foreach (string member in path["$.".Length..].Split('.'))
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(member, out at)) return null;
        return at;
    }

    // What a runtime publishes: the System.Runtime meter's instruments from .NET 9, its event counters before.
    private static ZabbixDotNetEvent[] Events(int major)
    {
        if (major >= 9)
        {
            const string Meter = "System.Runtime";
            return
            [
                new ZabbixDotNetIntervalClosed(),
                new ZabbixDotNetCounterValue(Meter, "dotnet.process.cpu.time", "s", "cpu.mode=system", null, 1.5),
                new ZabbixDotNetCounterValue(Meter, "dotnet.process.cpu.time", "s", "cpu.mode=user", null, 4.5),
                new ZabbixDotNetUpDownValue(Meter, "dotnet.process.cpu.count", "{cpu}", "", 8),
                new ZabbixDotNetUpDownValue(Meter, "dotnet.process.memory.working_set", "By", "", 85196800),
                .. ((string[])["gen0", "gen1", "gen2", "loh", "poh"]).Select(gen => new ZabbixDotNetUpDownValue(Meter, "dotnet.gc.last_collection.heap.size", "By", "gc.heap.generation=" + gen, 1000)),
                new ZabbixDotNetUpDownValue(Meter, "dotnet.gc.last_collection.memory.committed_size", "By", "", 9000000),
                new ZabbixDotNetCounterValue(Meter, "dotnet.gc.heap.total_allocated", "By", "", null, 123456),
                .. ((string[])["gen0", "gen1", "gen2"]).Select(gen => new ZabbixDotNetCounterValue(Meter, "dotnet.gc.collections", "{collection}", "gc.heap.generation=" + gen, null, 3)),
                new ZabbixDotNetCounterValue(Meter, "dotnet.gc.pause.time", "s", "", null, 0.25),
                new ZabbixDotNetUpDownValue(Meter, "dotnet.thread_pool.thread.count", "{thread}", "", 12),
                new ZabbixDotNetUpDownValue(Meter, "dotnet.thread_pool.queue.length", "{work_item}", "", 0),
                new ZabbixDotNetCounterValue(Meter, "dotnet.thread_pool.work_item.count", "{work_item}", "", null, 5000),
                new ZabbixDotNetCounterValue(Meter, "dotnet.monitor.lock_contentions", "{contention}", "", null, 7),
                new ZabbixDotNetCounterValue(Meter, "dotnet.exceptions", "{exception}", "error.type=InvalidOperationException", null, 2),
                new ZabbixDotNetCounterValue(Meter, "dotnet.jit.compiled_methods", "{method}", "", null, 900),
                new ZabbixDotNetCounterValue(Meter, "dotnet.jit.compilation.time", "s", "", null, 0.8),
                new ZabbixDotNetUpDownValue(Meter, "dotnet.assembly.count", "{assembly}", "", 40),
                new ZabbixDotNetAppContextSwitch("System.GC.Server", false),
            ];
        }
        List<ZabbixDotNetEvent> counters =
        [
            new ZabbixDotNetIntervalClosed(),
            new ZabbixDotNetCounterSample("cpu-usage", false, 3.2, "%"),
            new ZabbixDotNetCounterSample("time-in-gc", false, 1.5, "%"),
            new ZabbixDotNetCounterSample("gen-0-gc-count", true, 48, ""), new ZabbixDotNetCounterSample("gen-1-gc-count", true, 9, ""), new ZabbixDotNetCounterSample("gen-2-gc-count", true, 2, ""),
            new ZabbixDotNetCounterSample("working-set", false, 85.1968, "MB"),
            new ZabbixDotNetCounterSample("gc-committed", false, 9, "MB"),
            new ZabbixDotNetCounterSample("gen-0-size", false, 1000, "B"), new ZabbixDotNetCounterSample("gen-1-size", false, 1000, "B"), new ZabbixDotNetCounterSample("gen-2-size", false, 1000, "B"),
            new ZabbixDotNetCounterSample("loh-size", false, 1000, "B"), new ZabbixDotNetCounterSample("poh-size", false, 1000, "B"),
            new ZabbixDotNetCounterSample("alloc-rate", true, 123456, "B"),
            new ZabbixDotNetCounterSample("exception-count", true, 2, ""),
            new ZabbixDotNetCounterSample("monitor-lock-contention-count", true, 7, ""),
            new ZabbixDotNetCounterSample("threadpool-thread-count", false, 12, ""),
            new ZabbixDotNetCounterSample("threadpool-queue-length", false, 0, ""),
            new ZabbixDotNetCounterSample("threadpool-completed-items-count", true, 5000, ""),
            new ZabbixDotNetCounterSample("assembly-count", false, 40, ""),
            new ZabbixDotNetCounterSample("il-bytes-jitted", false, 100000, "B"),
            new ZabbixDotNetCounterSample("methods-jitted-count", false, 900, ""),
            new ZabbixDotNetCounterSample("time-in-jit", true, 800, "ms"),
            new ZabbixDotNetAppContextSwitch("System.GC.Server", true),
        ];
        if (major >= 8) counters.Add(new ZabbixDotNetCounterSample("total-pause-time-by-gc", true, 250, "ms"));
        if (major >= 7) counters.Add(new ZabbixDotNetProcessorCount(4));
        return [.. counters];
    }

    [GeneratedRegex(@"uuid: ([0-9a-f]{32})")]
    private static partial Regex Uuid();

    [GeneratedRegex(@"(?m)^ *type: ZABBIX_ACTIVE\n")]
    private static partial Regex ActiveType();

    [GeneratedRegex(@"\{\$([A-Z0-9._]+)(?::""[^""]*"")?\}")]
    private static partial Regex Macro();

    // A function's /T/key: up to its first comma at the key's end, which a key's own parameters never reach.
    [GeneratedRegex(@"/T/([a-z0-9._-]+\[[^\]]*\])")]
    private static partial Regex TemplateKey();

    [GeneratedRegex(@"//([a-z0-9._-]+\[[^\]]*\])")]
    private static partial Regex CalculatedKey();
}
