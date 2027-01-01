// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Community.Zabbix.Tests;

/// <summary>Whether a template's agent items are passive checks or active ones.</summary>
internal enum ZabbixTemplateChecks
{
    /// <summary>Zabbix agent: the server polls the agent.</summary>
    Passive,

    /// <summary>Zabbix agent (active): the agent asks for its checks and sends their values.</summary>
    Active,
}

/// <summary>How an item, a prototype or a discovery rule gets its value.</summary>
internal enum ZabbixTemplateItemKind
{
    /// <summary>An agent check of the template's type, on one of the package's keys.</summary>
    Agent,

    /// <summary>A dependent item of a master on the package's keys.</summary>
    Dependent,

    /// <summary>A calculated item over another prototype's history.</summary>
    Calculated,
}

/// <summary>
/// A JSONPath a dependent item takes its value by, as data: the template writes its <see cref="Text"/>, and the tests walk the
/// same path through the package's real JSON.
/// </summary>
internal interface IZabbixTemplatePath
{
    /// <summary>The JSONPath.</summary>
    string Text { get; }

    /// <summary>The preprocessing step: the JSONPath, and what its failure does.</summary>
    ZabbixTemplateStep Step { get; }
}

/// <summary>One preprocessing step, as the export names it.</summary>
/// <param name="Type">The step's type: <c>JSONPATH</c>, <c>CHANGE_PER_SECOND</c>, …</param>
/// <param name="Parameters">Its parameters; a step without any exports one empty parameter, as Zabbix's export does.</param>
/// <param name="ErrorHandler">"Custom on fail", when the step has one.</param>
/// <param name="ErrorHandlerParameter">The value "Custom on fail" sets, for <c>CUSTOM_VALUE</c>.</param>
internal sealed record ZabbixTemplateStep(string Type, IReadOnlyList<string> Parameters, string? ErrorHandler = null, string? ErrorHandlerParameter = null)
{
    /// <summary>A JSONPath whose failure discards the value, so the item keeps its last one.</summary>
    public static ZabbixTemplateStep JsonPath(string path) => new("JSONPATH", [path], "DISCARD_VALUE");

    /// <summary>A JSONPath whose failure sets <paramref name="value"/>, which goes on to the next step.</summary>
    public static ZabbixTemplateStep JsonPathOr(string path, string value) => new("JSONPATH", [path], "CUSTOM_VALUE", value);

    /// <summary>A script whose failure discards the value.</summary>
    public static ZabbixTemplateStep JavaScript(string code) => new("JAVASCRIPT", [code], "DISCARD_VALUE");

    /// <summary>Change per second: a running total as a rate; a decrease is discarded.</summary>
    public static ZabbixTemplateStep ChangePerSecond { get; } = new("CHANGE_PER_SECOND", [string.Empty]);

    /// <summary>Boolean to decimal.</summary>
    public static ZabbixTemplateStep BoolToDecimal { get; } = new("BOOL_TO_DECIMAL", [string.Empty]);

    /// <summary>A custom multiplier.</summary>
    public static ZabbixTemplateStep Multiplier(string factor) => new("MULTIPLIER", [factor]);

    /// <summary>Discard unchanged with heartbeat.</summary>
    public static ZabbixTemplateStep Heartbeat(string period) => new("DISCARD_UNCHANGED_HEARTBEAT", [period]);
}

/// <summary>A trigger or a trigger prototype; its expression names the template as <c>/T/</c>.</summary>
/// <param name="Id">Its stable id, which its uuid is made from.</param>
/// <param name="Name">Its name.</param>
/// <param name="Expression">Its expression, the template's name written <c>/T/</c>.</param>
/// <param name="Priority">Its severity, as the export names it.</param>
/// <param name="Scope">Its <c>scope</c> tag.</param>
internal sealed record ZabbixTemplateTrigger(string Id, string Name, string Expression, string Priority, string Scope)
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

/// <summary>An item or an item prototype: its key, how it gets its value, its type, and the runtimes it's meant for.</summary>
/// <param name="Id">Its stable id, which its uuid is made from: a renamed key keeps its uuid, and so its history.</param>
/// <param name="Name">Its name after its rule's prefix.</param>
/// <param name="Key">Its key.</param>
internal sealed record ZabbixTemplateItem(string Id, string Name, string Key)
{
    /// <summary>How it gets its value.</summary>
    public ZabbixTemplateItemKind Kind { get; init; } = ZabbixTemplateItemKind.Dependent;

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

    /// <summary>The JSONPath a dependent item reads its master's JSON by.</summary>
    public IZabbixTemplatePath? Path { get; init; }

    /// <summary>Its preprocessing: the step of <see cref="Path"/>, if any, comes first.</summary>
    public IReadOnlyList<ZabbixTemplateStep> Steps { get; init; } = [];

    /// <summary>Whether it's discovered unless an override says otherwise.</summary>
    public bool Discovered { get; init; } = true;

    /// <summary>The oldest runtime it's meant for, its major version.</summary>
    public int FirstMajor { get; init; } = 6;

    /// <summary>The newest runtime it's meant for.</summary>
    public int LastMajor { get; init; } = int.MaxValue;

    /// <summary>Its triggers or trigger prototypes of this one item.</summary>
    public IReadOnlyList<ZabbixTemplateTrigger> Triggers { get; init; } = [];

    /// <summary>Every step, in order.</summary>
    public IEnumerable<ZabbixTemplateStep> Preprocessing => Path is { } path ? Steps.Prepend(path.Step) : Steps;
}

/// <summary>A graph prototype and its items, each a key and a colour, on the left axis unless said.</summary>
internal sealed record ZabbixTemplateGraph(string Id, string Name, IReadOnlyList<(string Key, string Color, bool Right)> Items);

/// <summary>An override: a filter on one LLD macro, and operations that turn prototypes off or on by their names.</summary>
internal sealed record ZabbixTemplateOverride(string Name, string Macro, string Pattern, IReadOnlyList<(string Object, string Pattern, bool Discover)> Operations);

/// <summary>A user macro of the template.</summary>
internal sealed record ZabbixTemplateMacro(string Name, string Value, string Description);

/// <summary>A condition of a discovery rule's filter: its macro matches the pattern, or doesn't.</summary>
internal sealed record ZabbixTemplateCondition(string Macro, string Pattern, bool NotMatches = false);

/// <summary>A discovery rule: its key and how it gets its rows, its filter and lost resources, and its prototypes.</summary>
/// <param name="Id">Its stable id, which its uuid is made from.</param>
/// <param name="Name">Its name.</param>
/// <param name="Key">Its key: an agent's, or any key of its own for a dependent rule.</param>
internal sealed record ZabbixTemplateRule(string Id, string Name, string Key)
{
    /// <summary>How it gets its rows: an agent check, or a dependent item of a master.</summary>
    public ZabbixTemplateItemKind Kind { get; init; } = ZabbixTemplateItemKind.Agent;

    /// <summary>A dependent rule's master key.</summary>
    public string? Master { get; init; }

    /// <summary>An agent rule's update interval.</summary>
    public string? Delay { get; init; }

    /// <summary>Its filter's conditions, all of which a row meets.</summary>
    public IReadOnlyList<ZabbixTemplateCondition> Filter { get; init; } = [];

    /// <summary>How long a lost resource is kept.</summary>
    public string? Lifetime { get; init; }

    /// <summary>When a lost resource is disabled, as the export names it: <c>DISABLE_NEVER</c>, <c>DISABLE_AFTER</c>; Zabbix's default, at once, when null.</summary>
    public string? EnabledLifetimeType { get; init; }

    /// <summary>After how long a lost resource is disabled, for <c>DISABLE_AFTER</c>.</summary>
    public string? EnabledLifetime { get; init; }

    /// <summary>What it discovers.</summary>
    public required string Description { get; init; }

    /// <summary>What every prototype's name starts with: its row's macros.</summary>
    public required string NamePrefix { get; init; }

    /// <summary>The tags every item prototype carries beside its <c>component</c>: its row's.</summary>
    public IReadOnlyList<(string Tag, string Value)> Tags { get; init; } = [];

    /// <summary>Its preprocessing.</summary>
    public IReadOnlyList<ZabbixTemplateStep> Steps { get; init; } = [];

    /// <summary>Its item prototypes.</summary>
    public IReadOnlyList<ZabbixTemplateItem> Items { get; init; } = [];

    /// <summary>Its trigger prototypes of more than one item; a trigger of one item is the item's.</summary>
    public IReadOnlyList<ZabbixTemplateTrigger> Triggers { get; init; } = [];

    /// <summary>Its graph prototypes.</summary>
    public IReadOnlyList<ZabbixTemplateGraph> Graphs { get; init; } = [];

    /// <summary>Its overrides, in order.</summary>
    public IReadOnlyList<ZabbixTemplateOverride> Overrides { get; init; } = [];

    /// <summary>Every trigger prototype: the items' and the rule's own.</summary>
    public IEnumerable<ZabbixTemplateTrigger> AllTriggers => Items.SelectMany(item => item.Triggers).Concat(Triggers);
}

/// <summary>One template file: which template it writes, passive or active, and what its uuids are made from.</summary>
/// <param name="Slug">The template's folder name, which its uuids are made from.</param>
/// <param name="Checks">Passive or active.</param>
/// <param name="Name">The template's technical and visible name.</param>
internal sealed record ZabbixTemplateFile(string Slug, ZabbixTemplateChecks Checks, string Name)
{
    /// <summary>
    /// A uuid made from a stable id: the first 16 bytes of the id's SHA-256 with the version and variant bits of a UUIDv4, the
    /// form Zabbix's API requires (<c>CApiInputValidator::validateUuid</c>). The same id always makes the same uuid, so an
    /// import updates what it imported before, and no two files share one.
    /// </summary>
    /// <param name="id">The entity's stable id.</param>
    /// <returns>32 lower-case hexadecimal digits.</returns>
    public string Uuid(string id)
    {
        string checks = Checks == ZabbixTemplateChecks.Active ? "active" : "passive";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"community-zabbix/{Slug}/{checks}/{id}"));
        hash[6] = (byte)(0x40 | (hash[6] & 0x0F));
        hash[8] = (byte)(0x80 | (hash[8] & 0x3F));
        return Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }

    /// <summary>An agent item's type: active checks name theirs, passive ones are the default.</summary>
    public string? AgentType => Checks == ZabbixTemplateChecks.Active ? "ZABBIX_ACTIVE" : null;
}

/// <summary>
/// Writes a template's parts as Zabbix's 7.0 export holds them, in the 7.0 schema's order with defaults left out
/// (<c>C70XmlValidator</c>), the content classes (<see cref="DotNetTemplate"/>, <see cref="AspNetCoreTemplate"/>) saying what
/// each holds.
/// </summary>
internal static class ZabbixTemplateWriter
{
    /// <summary>The template group of Zabbix's own application templates, with Zabbix's uuid, so an import finds it.</summary>
    public const string GroupName = "Templates/Applications";

    /// <summary>The group's uuid in every template Zabbix ships.</summary>
    public const string GroupUuid = "a571c0d144b14fd4a87a9d9b2aa9fcd6";

    /// <summary>The vendor the templates name.</summary>
    public const string Vendor = "Community.Zabbix";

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

    /// <summary>The file's leading comment: the licence, what it is, and where it's made.</summary>
    /// <param name="name">The template's name.</param>
    /// <param name="generator">The generator's file name in the test project.</param>
    /// <returns>The comment's lines.</returns>
    public static string[] Comments(string name, string generator) =>
    [
        // REUSE-IgnoreStart
        "This Source Code Form is subject to the terms of the Mozilla Public",
        "License, v. 2.0. If a copy of the MPL was not distributed with this",
        "file, You can obtain one at https://mozilla.org/MPL/2.0/.",
        "SPDX-FileCopyrightText: 2026 Community Zabbix contributors",
        "SPDX-License-Identifier: MPL-2.0",
        // REUSE-IgnoreEnd
        string.Empty,
        $"{name}: Zabbix's 7.0 export format, which 7.0, 7.4 and 8.0 import.",
        $"Generated from tests/Zabbix.Tests/{generator} by tools/regenerate-templates.sh: edit the generator, not this file.",
    ];

    /// <summary>The document around a template: the 7.0 version, the template group, the template.</summary>
    /// <param name="template">The template's map.</param>
    /// <returns>The document's map.</returns>
    public static YamlMap Document(YamlMap template) => new()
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

    /// <summary>The template's vendor: this SDK, at its version.</summary>
    public static YamlMap VendorOf(string version) => new() { { "name", Vendor }, { "version", version } };

    /// <summary>The template's groups.</summary>
    public static object[] Groups() => [new YamlMap { { "name", GroupName } }];

    /// <summary>The macros, by name.</summary>
    public static object[] Macros(IEnumerable<ZabbixTemplateMacro> macros)
        => [.. macros.OrderBy(macro => macro.Name, StringComparer.Ordinal).Select(macro => (object)new YamlMap { { "macro", macro.Name }, { "value", macro.Value }, { "description", macro.Description } })];

    /// <summary>A discovery rule, its prototypes sorted as Zabbix's export sorts them: items by key, triggers and graphs by name.</summary>
    public static YamlMap Rule(ZabbixTemplateFile file, ZabbixTemplateRule rule) => new()
    {
        { "uuid", file.Uuid(rule.Id) },
        { "name", rule.Name },
        { "type", rule.Kind == ZabbixTemplateItemKind.Dependent ? "DEPENDENT" : file.AgentType },
        { "key", rule.Key },
        { "delay", rule.Kind == ZabbixTemplateItemKind.Dependent ? "0" : rule.Delay },
        { "filter", Filter(rule.Filter) },
        { "lifetime", rule.Lifetime },
        { "enabled_lifetime_type", rule.EnabledLifetimeType },
        { "enabled_lifetime", rule.EnabledLifetime },
        { "description", rule.Description },
        { "item_prototypes", rule.Items.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => (object)Item(file, item, rule.NamePrefix, rule.Tags, prototype: true)).ToArray() },
        { "trigger_prototypes", rule.Triggers.OrderBy(trigger => trigger.Name, StringComparer.Ordinal).Select(trigger => (object)Trigger(file, trigger, prototype: true)).ToArray() },
        { "graph_prototypes", rule.Graphs.OrderBy(graph => graph.Name, StringComparer.Ordinal).Select(graph => (object)Graph(file, graph)).ToArray() },
        { "master_item", rule.Master is { } master ? new YamlMap { { "key", master } } : null },
        { "preprocessing", rule.Steps.Select(step => (object)Step(step)).ToArray() },
        { "overrides", rule.Overrides.Select((over, index) => (object)Override(over, index + 1)).ToArray() },
    };

    /// <summary>An item, or an item prototype of a rule whose names start with <paramref name="prefix"/> and that carries <paramref name="tags"/>.</summary>
    public static YamlMap Item(ZabbixTemplateFile file, ZabbixTemplateItem item, string prefix, IReadOnlyList<(string Tag, string Value)> tags, bool prototype)
    {
        bool numeric = item.ValueType is "UNSIGNED" or "FLOAT";
        return new YamlMap
        {
            { "uuid", file.Uuid(item.Id) },
            { "name", prefix + item.Name },
            {
                "type", item.Kind switch
                {
                    ZabbixTemplateItemKind.Agent => file.AgentType,
                    ZabbixTemplateItemKind.Calculated => "CALCULATED",
                    _ => "DEPENDENT",
                }
            },
            { "key", item.Key },
            { "delay", item.Kind == ZabbixTemplateItemKind.Dependent ? "0" : item.Delay },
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
            { "tags", Tags([.. tags, ("component", item.Component)]) },
            { prototype ? "trigger_prototypes" : "triggers", item.Triggers.Select(trigger => (object)Trigger(file, trigger, prototype)).ToArray() },
        };
    }

    /// <summary>A preprocessing step.</summary>
    public static YamlMap Step(ZabbixTemplateStep step) => new()
    {
        { "type", step.Type },
        { "parameters", step.Parameters.Cast<object>().ToArray() },
        { "error_handler", step.ErrorHandler },
        { "error_handler_params", step.ErrorHandlerParameter },
    };

    /// <summary>A trigger, or a trigger prototype.</summary>
    public static YamlMap Trigger(ZabbixTemplateFile file, ZabbixTemplateTrigger trigger, bool prototype) => new()
    {
        { "uuid", file.Uuid(trigger.Id) },
        { "expression", trigger.ExpressionFor(file.Name) },
        { "name", trigger.Name },
        { "event_name", trigger.EventName },
        { "opdata", trigger.OperationalData },
        { "discover", !prototype || trigger.Discovered ? null : "NO_DISCOVER" },
        { "priority", trigger.Priority },
        { "description", trigger.Description },
        { "manual_close", trigger.ManualClose ? "YES" : null },
        { "tags", Tags(("scope", trigger.Scope)) },
    };

    /// <summary>A graph prototype, its items on the template.</summary>
    public static YamlMap Graph(ZabbixTemplateFile file, ZabbixTemplateGraph graph) => new()
    {
        { "uuid", file.Uuid(graph.Id) },
        { "name", graph.Name },
        {
            "graph_items", graph.Items.Select((entry, index) => (object)new YamlMap
            {
                { "sortorder", index == 0 ? null : ZabbixTemplateYaml.Number(index) },
                { "color", entry.Color },
                { "yaxisside", entry.Right ? "RIGHT" : null },
                { "item", new YamlMap { { "host", file.Name }, { "key", entry.Key } } },
            }).ToArray()
        },
    };

    /// <summary>A value map.</summary>
    public static YamlMap ValueMap(ZabbixTemplateFile file, string name, params (string Value, string NewValue)[] mappings) => new()
    {
        { "uuid", file.Uuid("valuemap:" + name) },
        { "name", name },
        { "mappings", mappings.Select(mapping => (object)new YamlMap { { "value", mapping.Value }, { "newvalue", mapping.NewValue } }).ToArray() },
    };

    /// <summary>Tags, sorted by name and then value, as Zabbix's export sorts them.</summary>
    public static object[] Tags(params (string Tag, string Value)[] tags)
        => [.. tags.OrderBy(tag => tag.Tag, StringComparer.Ordinal).ThenBy(tag => tag.Value, StringComparer.Ordinal).Select(tag => (object)new YamlMap { { "tag", tag.Tag }, { "value", tag.Value } })];

    /// <summary>A dashboard widget at its place.</summary>
    public static YamlMap Widget(string type, string? name, int x, int y, int width, int height, object[] fields) => new()
    {
        { "type", type },
        { "name", name },
        { "x", x == 0 ? null : ZabbixTemplateYaml.Number(x) },
        { "y", y == 0 ? null : ZabbixTemplateYaml.Number(y) },
        { "width", ZabbixTemplateYaml.Number(width) },
        { "height", ZabbixTemplateYaml.Number(height) },
        { "fields", fields },
    };

    /// <summary>A widget's field.</summary>
    public static YamlMap Field(string type, string name, string value) => new() { { "type", type }, { "name", name }, { "value", value } };

    /// <summary>A graph-prototype widget's field naming the graph prototype it shows.</summary>
    public static YamlMap GraphPrototypeField(string template, string graph)
        => new() { { "type", "GRAPH_PROTOTYPE" }, { "name", "graphid.0" }, { "value", new YamlMap { { "host", template }, { "name", graph } } } };

    /// <summary>A page's widgets in the order Zabbix exports them, by column and then by row, so a comparison with an export finds them where they are.</summary>
    public static object[] Ordered(IEnumerable<(int X, int Y, YamlMap Widget)> widgets) => [.. widgets.OrderBy(widget => widget.X).ThenBy(widget => widget.Y).Select(widget => (object)widget.Widget)];

    /// <summary>A source of the five capital letters each widget's <c>reference</c> field holds, unique in the dashboard, as Zabbix's exports have them.</summary>
    public static Func<string> References()
    {
        int reference = 0;
        return () =>
        {
            int n = reference++;
            var letters = new char[5];
            for (int i = 4; i >= 0; i--)
            {
                letters[i] = (char)('A' + (n % 26));
                n /= 26;
            }
            return new string(letters);
        };
    }

    // A filter whose conditions all hold: each macro's pattern matched, or not matched.
    private static YamlMap? Filter(IReadOnlyList<ZabbixTemplateCondition> conditions) => conditions.Count == 0 ? null : new YamlMap
    {
        { "evaltype", "AND" },
        {
            "conditions", conditions.Select((condition, index) => (object)new YamlMap
            {
                { "macro", condition.Macro },
                { "value", condition.Pattern },
                { "operator", condition.NotMatches ? "NOT_MATCHES_REGEX" : null },
                { "formulaid", ((char)('A' + index)).ToString() },
            }).ToArray()
        },
    };

    private static YamlMap Override(ZabbixTemplateOverride over, int step) => new()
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
}
