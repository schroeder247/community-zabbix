// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Community.Zabbix.ConfigurationSchemaGenerator;

/// <summary>What the build passes: the assembly, its references, and the sections its project lists.</summary>
internal sealed class SchemaArguments
{
    public string Assembly { get; private set; } = "";

    public string Documentation { get; private set; } = "";

    public string Output { get; private set; } = "";

    public List<string> References { get; } = [];

    public List<SchemaSection> Sections { get; } = [];

    public HashSet<string> MachineDefaults { get; } = new(StringComparer.Ordinal);

    public static SchemaArguments Parse(string[] lines)
    {
        var arguments = new SchemaArguments();
        foreach (string line in lines.Where(line => line.Length > 0))
        {
            string[] fields = line.Split('\t');
            switch (fields[0])
            {
                case "assembly": arguments.Assembly = fields[1]; break;
                case "documentation": arguments.Documentation = fields[1]; break;
                case "output": arguments.Output = fields[1]; break;
                case "reference": arguments.References.Add(fields[1]); break;
                case "nodefault": arguments.MachineDefaults.Add(fields[1]); break;
                case "section":
                    arguments.Sections.Add(new SchemaSection(fields[1], Field(fields, 2), Field(fields, 3)?.Split('|') ?? [], Field(fields, 4), Field(fields, 5)));
                    break;
                default: throw new InvalidOperationException($"unknown argument kind '{fields[0]}'");
            }
        }
        return arguments;
    }

    private static string? Field(string[] fields, int index) => index < fields.Length && fields[index].Length > 0 ? fields[index] : null;
}

/// <summary>A path of the configuration and what binds there: an options type, or a key with its names.</summary>
internal sealed record SchemaSection(string Path, string? Type, string[] Names, string? Default, string? Description);

/// <summary>
/// Writes the schema the way dotnet/aspire's ConfigurationSchemaGenerator shapes it: nested <c>properties</c> from the root,
/// a <c>{name}</c> segment as <c>additionalProperties</c>, each key's type, enum names, the <c>TimeSpan</c> pattern, the
/// summary of its XML documentation, and its default. Keys are what the configuration binder binds: a public property with
/// a public setter, or a get-only one that holds an object or a collection, of a type the binder reads from text or builds.
/// </summary>
internal static class ConfigurationSchemaWriter
{
    // Aspire's pattern for what TimeSpan.Parse reads from configuration ("c" format, an optional sign and days).
    private const string TimeSpanPattern = @"^-?(\d{1,7}|((\d{1,7}[\.:])?(([01]?\d|2[0-3]):[0-5]?\d|([01]?\d|2[0-3]):[0-5]?\d:[0-5]?\d)(\.\d{1,7})?))$";

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly string[] s_keywordOrder =
        ["type", "description", "enum", "anyOf", "pattern", "format", "items", "properties", "additionalProperties", "default"];

    public static string Write(SchemaArguments arguments)
    {
        var context = new SchemaLoadContext(arguments.References);
        try
        {
            Assembly assembly = context.LoadFile(arguments.Assembly);
            var writer = new SchemaBuilder(new Documentation(context, assembly, arguments.Documentation), arguments.MachineDefaults);
            foreach (SchemaSection section in arguments.Sections)
            {
                if (section.Type is null)
                    writer.AddKey(section);
                else
                    writer.AddType(section.Path, Find(context, assembly, section.Type));
            }
            return Ordered(writer.Root)!.ToJsonString(s_json).ReplaceLineEndings("\n") + "\n";
        }
        finally
        {
            context.Unload();
        }
    }

    // The options type by its full name, in the assembly or one it references.
    private static Type Find(SchemaLoadContext context, Assembly assembly, string name)
        => assembly.GetType(name)
           ?? assembly.GetReferencedAssemblies().Select(context.TryLoad).Select(reference => reference?.GetType(name)).FirstOrDefault(type => type is not null)
           ?? throw new InvalidOperationException($"the type '{name}' is in neither {assembly.GetName().Name} nor an assembly it references");

    // A stable file: a schema's keywords in one order, and the keys of each properties map sorted, as Aspire writes them.
    private static JsonNode? Ordered(JsonNode? node) => node switch
    {
        JsonObject schema => Copy(schema.OrderBy(entry => Array.IndexOf(s_keywordOrder, entry.Key)),
            (key, value) => key == "properties" ? Copy(((JsonObject)value!).OrderBy(entry => entry.Key, StringComparer.Ordinal), (_, child) => Ordered(child)) : Ordered(value)),
        JsonArray array => new JsonArray([.. array.Select(Ordered)]),
        null => null,
        _ => node.DeepClone(),
    };

    private static JsonObject Copy(IEnumerable<KeyValuePair<string, JsonNode?>> entries, Func<string, JsonNode?, JsonNode?> map)
    {
        var copy = new JsonObject();
        foreach ((string key, JsonNode? value) in entries)
            copy[key] = map(key, value);
        return copy;
    }

    private sealed class SchemaBuilder(Documentation documentation, HashSet<string> machineDefaults)
    {
        private readonly Stack<Type> _building = new();

        public JsonObject Root { get; } = new() { ["type"] = "object" };

        public void AddType(string path, Type type)
        {
            object? instance = Create(type);
            JsonObject node = Build(type, instance) ?? throw new InvalidOperationException($"'{type.FullName}' has no key the configuration binder binds");
            if (documentation.Summary(type) is { } summary)
                node["description"] = summary;
            Merge(Slot(path), node);
        }

        public void AddKey(SchemaSection section)
        {
            var node = new JsonObject { ["enum"] = new JsonArray([.. section.Names.Select(name => (JsonNode?)name)]) };
            if (section.Description is { } description)
                node["description"] = description;
            if (section.Default is { } value)
                node["default"] = value;
            Merge(Slot(section.Path), node);
        }

        // The object a path names, made on the way down: a {name} segment is any key of a map.
        private JsonObject Slot(string path)
        {
            JsonObject node = Root;
            foreach (string segment in path.Split(':'))
            {
                node["type"] = "object";
                if (segment.StartsWith('{', StringComparison.Ordinal))
                {
                    node = node["additionalProperties"] as JsonObject ?? Set(node, "additionalProperties", new JsonObject());
                }
                else
                {
                    JsonObject properties = node["properties"] as JsonObject ?? Set(node, "properties", new JsonObject());
                    node = properties[segment] as JsonObject ?? Set(properties, segment, new JsonObject());
                }
            }
            return node;
        }

        private static JsonObject Set(JsonObject parent, string key, JsonObject child)
        {
            parent[key] = child;
            return child;
        }

        private static void Merge(JsonObject target, JsonObject source)
        {
            foreach ((string key, JsonNode? value) in source.ToList())
            {
                if (key == "properties" && target[key] is JsonObject properties && value is JsonObject added)
                {
                    foreach ((string name, JsonNode? child) in added.ToList())
                    {
                        if (!properties.ContainsKey(name))
                            properties[name] = child?.DeepClone();
                    }
                }
                else if (!target.ContainsKey(key))
                {
                    target[key] = value?.DeepClone();
                }
            }
        }

        // The schema of a value of this type, or null when the binder binds nothing of it.
        private JsonObject? Build(Type type, object? instance)
        {
            Type actual = Nullable.GetUnderlyingType(type) ?? type;
            if (Scalar(actual) is { } leaf)
                return leaf;
            if (ElementOf(actual) is { } elementType)
                return Build(elementType, Create(elementType)) is { } items ? new JsonObject { ["type"] = "array", ["items"] = items } : null;
            if (ValueOf(actual) is { } valueType)
                return Build(valueType, Create(valueType)) is { } values ? new JsonObject { ["type"] = "object", ["additionalProperties"] = values } : null;
            if (!Buildable(actual) || _building.Contains(actual))
                return null;
            _building.Push(actual);
            try
            {
                var properties = new JsonObject();
                foreach (PropertyInfo property in Bindable(actual))
                {
                    object? current = instance is null ? null : Read(property, instance);
                    bool settable = property.SetMethod is { IsPublic: true };
                    Type propertyType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                    bool scalar = Scalar(propertyType) is not null;
                    // A get-only property binds only into what it already holds: an object or a collection.
                    if (!settable && (scalar || propertyType.IsArray || current is null))
                        continue;
                    if (Build(property.PropertyType, scalar ? null : current ?? Create(propertyType)) is not { } node)
                        continue;
                    if ((documentation.Summary(property) ?? (scalar ? null : documentation.Summary(propertyType))) is { } summary)
                        node["description"] = summary;
                    if (scalar && current is not null && !machineDefaults.Contains($"{property.DeclaringType!.FullName}.{property.Name}") && Default(current) is { } value)
                        node["default"] = value;
                    properties[KeyOf(property)] = node;
                }
                return properties.Count == 0 ? null : new JsonObject { ["type"] = "object", ["properties"] = properties };
            }
            finally
            {
                _building.Pop();
            }
        }

        private static JsonObject? Scalar(Type type)
        {
            if (type.IsEnum)
            {
                JsonArray names = [.. Enum.GetNames(type).Select(name => (JsonNode?)name)];
                if (!type.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == "System.FlagsAttribute"))
                    return new JsonObject { ["enum"] = names };
                // A flags value is its names joined by commas, as Enum.Parse reads it: complete a name, accept the list.
                string name = $"({string.Join('|', Enum.GetNames(type))})";
                return new JsonObject
                {
                    ["anyOf"] = new JsonArray(
                        new JsonObject { ["enum"] = names },
                        new JsonObject { ["type"] = "string", ["pattern"] = $@"^\s*{name}(\s*,\s*{name})*\s*$" }),
                };
            }
            return type.FullName switch
            {
                "System.String" or "System.Char" or "System.Version" or "System.Globalization.CultureInfo" or "System.Byte[]"
                    => new JsonObject { ["type"] = "string" },
                "System.Boolean" => new JsonObject { ["type"] = "boolean" },
                "System.SByte" or "System.Byte" or "System.Int16" or "System.UInt16" or "System.Int32" or "System.UInt32" or "System.Int64"
                    or "System.UInt64" or "System.Int128" or "System.UInt128" => new JsonObject { ["type"] = "integer" },
                "System.Half" or "System.Single" or "System.Double" or "System.Decimal" => new JsonObject { ["type"] = new JsonArray("number", "string") },
                "System.TimeSpan" => new JsonObject { ["type"] = "string", ["pattern"] = TimeSpanPattern },
                "System.Uri" => new JsonObject { ["type"] = "string", ["format"] = "uri" },
                "System.Guid" => new JsonObject { ["type"] = "string", ["format"] = "uuid" },
                "System.DateTime" or "System.DateTimeOffset" => new JsonObject { ["type"] = "string", ["format"] = "date-time" },
                _ => null,
            };
        }

        private static Type? ElementOf(Type type)
        {
            if (type.IsArray)
                return type.GetArrayRank() == 1 ? type.GetElementType() : null;
            return type.IsGenericType && type.GetGenericTypeDefinition().FullName is
                "System.Collections.Generic.IEnumerable`1" or "System.Collections.Generic.ICollection`1" or "System.Collections.Generic.IList`1"
                or "System.Collections.Generic.IReadOnlyCollection`1" or "System.Collections.Generic.IReadOnlyList`1" or "System.Collections.Generic.ISet`1"
                or "System.Collections.Generic.IReadOnlySet`1" or "System.Collections.Generic.List`1" or "System.Collections.Generic.HashSet`1"
                or "System.Collections.Generic.SortedSet`1" or "System.Collections.ObjectModel.Collection`1"
                ? type.GetGenericArguments()[0]
                : null;
        }

        private static Type? ValueOf(Type type)
            => type.IsGenericType && type.GetGenericTypeDefinition().FullName is
                "System.Collections.Generic.IDictionary`2" or "System.Collections.Generic.IReadOnlyDictionary`2"
                or "System.Collections.Generic.Dictionary`2" or "System.Collections.Generic.SortedDictionary`2"
                && Scalar(type.GetGenericArguments()[0]) is not null
                ? type.GetGenericArguments()[1]
                : null;

        // An object the binder can make and fill: no delegate, interface or abstract class, and a way to create it.
        private static bool Buildable(Type type)
            => !type.IsAbstract && !type.IsInterface && !type.IsPointer && !type.IsByRef && !type.ContainsGenericParameters
               && type.FullName != "System.Object" && !typeof(Delegate).IsAssignableFrom(type)
               && (type.IsValueType || type.GetConstructor(Type.EmptyTypes) is not null);

        // The public instance properties the binder sets, the most derived one of each name.
        private static IEnumerable<PropertyInfo> Bindable(Type type)
            => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.GetIndexParameters().Length == 0 && property.GetMethod is { IsPublic: true })
                .GroupBy(property => property.Name, StringComparer.Ordinal)
                .Select(group => group.OrderByDescending(property => Depth(property.DeclaringType)).First());

        private static int Depth(Type? type)
        {
            int depth = 0;
            for (; type is not null; type = type.BaseType)
                depth++;
            return depth;
        }

        private static string KeyOf(PropertyInfo property)
            => property.GetCustomAttributesData()
                   .FirstOrDefault(attribute => attribute.AttributeType.FullName == "Microsoft.Extensions.Configuration.ConfigurationKeyNameAttribute")?
                   .ConstructorArguments[0].Value as string
               ?? property.Name;

        private static object? Create(Type type)
        {
            Type actual = Nullable.GetUnderlyingType(type) ?? type;
            if (!Buildable(actual) || Scalar(actual) is not null)
                return null;
            try
            {
                return Activator.CreateInstance(actual);
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }

        private static object? Read(PropertyInfo property, object instance)
        {
            try
            {
                return property.GetValue(instance);
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }

        // The value a fresh options object holds, written as configuration spells it. A name the machine gives (its host or
        // user name) is never one: the schema is the same file on every machine.
        private static JsonNode? Default(object value) => value switch
        {
            bool flag => flag,
            string text when text.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
                             || text.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase) => null,
            string text => text,
            TimeSpan span => span.ToString("c", CultureInfo.InvariantCulture),
            Enum member => member.ToString(),
            Uri uri => uri.OriginalString,
            sbyte or byte or short or ushort or int or uint or long => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            ulong number => number,
            float or double when double.IsFinite(Convert.ToDouble(value, CultureInfo.InvariantCulture)) => Convert.ToDouble(value, CultureInfo.InvariantCulture),
            decimal number => number,
            _ => null,
        };
    }

    /// <summary>The summaries of the XML documentation files beside the assembly and its references.</summary>
    private sealed class Documentation(SchemaLoadContext context, Assembly assembly, string file)
    {
        private readonly Dictionary<string, Dictionary<string, XElement>> _files = new(StringComparer.Ordinal);

        public string? Summary(Type type) => Describe(Member(type.Assembly, $"T:{Id(type)}"));

        // An override that inherits its documentation finds it on the class it overrides.
        public string? Summary(PropertyInfo property)
        {
            for (Type? owner = property.DeclaringType; owner is not null; owner = owner.BaseType)
            {
                XElement? member = Member(owner.Assembly, $"P:{Id(owner)}.{property.Name}");
                if (member?.Element("inheritdoc")?.Attribute("cref")?.Value is { } cref)
                    member = Member(owner.Assembly, cref);
                if (Describe(member) is { } summary)
                    return summary;
            }
            return null;
        }

        // A type's documentation id: the generic definition's name, nested types joined with a dot.
        private static string Id(Type type) => (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName!.Replace('+', '.');

        private XElement? Member(Assembly owner, string id)
        {
            string name = owner.GetName().Name!;
            if (!_files.TryGetValue(name, out Dictionary<string, XElement>? members))
            {
                string? path = owner == assembly ? file : context.PathOf(name) is { } reference ? Path.ChangeExtension(reference, ".xml") : null;
                members = new(StringComparer.Ordinal);
                if (path is not null && File.Exists(path))
                {
                    foreach (XElement member in XDocument.Load(path).Root?.Element("members")?.Elements("member") ?? [])
                        members.TryAdd(member.Attribute("name")?.Value ?? "", member);
                }
                _files[name] = members;
            }
            return members.GetValueOrDefault(id);
        }

        // The summary as plain text: references by their name, code as written, a paragraph after a blank line.
        private static string? Describe(XElement? member)
        {
            if (member?.Element("summary") is not { } summary)
                return null;
            var text = new StringBuilder();
            Append(summary, text);
            string described = string.Join("\n\n", text.ToString().Split('\u2029')
                .Select(paragraph => string.Join(' ', paragraph.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
                .Where(paragraph => paragraph.Length > 0));
            return described.Length > 0 ? described : null;
        }

        private static void Append(XElement element, StringBuilder text)
        {
            foreach (XNode node in element.Nodes())
            {
                switch (node)
                {
                    case XText content:
                        text.Append(content.Value);
                        break;
                    case XElement { Name.LocalName: "para" } paragraph:
                        text.Append('\u2029');
                        Append(paragraph, text);
                        text.Append('\u2029');
                        break;
                    case XElement { Name.LocalName: "see" or "seealso" } reference when !reference.Nodes().Any():
                        text.Append(reference.Attribute("langword")?.Value ?? Name(reference.Attribute("cref")?.Value) ?? reference.Attribute("href")?.Value);
                        break;
                    case XElement { Name.LocalName: "paramref" or "typeparamref" } parameter:
                        text.Append(parameter.Attribute("name")?.Value);
                        break;
                    case XElement child:
                        Append(child, text);
                        break;
                }
            }
        }

        // A cref's member name: "P:Community.Zabbix.ZabbixClientOptions.UserName" reads "UserName".
        private static string? Name(string? cref)
        {
            if (cref is null)
                return null;
            string name = cref.Length > 2 && cref[1] == ':' ? cref[2..] : cref;
            int parameters = name.IndexOf('(', StringComparison.Ordinal);
            name = parameters >= 0 ? name[..parameters] : name;
            name = name[(name.LastIndexOf('.', StringComparison.Ordinal) + 1)..];
            int arity = name.IndexOf('`', StringComparison.Ordinal);
            return arity >= 0 ? name[..arity] : name;
        }
    }
}
