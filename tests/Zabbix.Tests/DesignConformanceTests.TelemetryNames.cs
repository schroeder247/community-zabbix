// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.Hosting;
using Community.Zabbix.Listening;
using Community.Zabbix.Protocol;
using Community.Zabbix.Tests.Conformance;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// The telemetry's names are a public contract: every instrument, tag, event and span name the libraries write under
/// <c>zabbix.</c> is a constant of <see cref="ZabbixTelemetryNames"/>, every scope carries its library's version, and the
/// PublicAPI files record each constant's value, so a renamed instrument fails a test and shows in review.
/// </summary>
public sealed partial class DesignConformanceTests
{
    /// <summary>Every constant value of <see cref="ZabbixTelemetryNames"/>'s nested classes, by class.</summary>
    private static Dictionary<string, HashSet<string>> TelemetryNameConstants() => typeof(ZabbixTelemetryNames).GetNestedTypes()
        .ToDictionary(type => type.Name, type => type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal));

    /// <summary>
    /// Read from the IL, so a literal a layer writes beside the constants is caught too: every string the libraries load
    /// that starts with <c>zabbix.</c> is one of <see cref="ZabbixTelemetryNames"/>'s constants, or a word of Zabbix's own
    /// protocol (a request such as <c>zabbix.stats</c>, and an item key named for one, the frontend's <c>zabbix.php</c>).
    /// </summary>
    // Reads the libraries' whole call graph, which the first such test builds (10 to 17 s).
    [Trait("Category", "Slow")]
    [Fact]
    public void Every_zabbix_name_the_libraries_write_is_a_constant_of_the_telemetry_names()
    {
        HashSet<string> known = [.. TelemetryNameConstants().Values.SelectMany(names => names), .. ZabbixRequestTable.Requests, "zabbix.php"];

        List<string> offenders = [.. CallGraph.Of.Methods
            .SelectMany(method => CallGraph.Of.Instructions(method).Select(instruction => (method, Text: instruction.Operand as string)))
            .Where(entry => entry.Text is { } text && text.StartsWith("zabbix.", StringComparison.Ordinal) && !known.Contains(text.Split('[', 2)[0]))
            .Select(entry => $"{Describe(entry.method)} writes \"{entry.Text}\", which ZabbixTelemetryNames doesn't declare")
            .Distinct()];
        AssertNone(offenders);
    }

    /// <summary>
    /// One public constant per name: a <c>const</c> is compiled into its callers, so a second home for a telemetry name could
    /// never be removed after a release. No public constant whose value starts with <c>zabbix.</c> is declared outside
    /// <see cref="ZabbixTelemetryNames"/>.
    /// </summary>
    [Fact]
    public void Every_public_constant_holding_a_zabbix_name_is_one_of_the_telemetry_names()
    {
        AssertNone(Libraries.PublicTypes
            .Where(type => type != typeof(ZabbixTelemetryNames) && type.DeclaringType != typeof(ZabbixTelemetryNames))
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(field => field.IsLiteral && field.GetRawConstantValue() is string text && text.StartsWith("zabbix.", StringComparison.Ordinal))
            .Select(field => $"{field.DeclaringType!.FullName}.{field.Name} = \"{field.GetRawConstantValue()}\" is a second home for a name of ZabbixTelemetryNames"));
    }

    /// <summary>
    /// The instruments each layer creates are exactly <see cref="ZabbixTelemetryNames.Instruments"/>: a
    /// <see cref="MeterListener"/> on one meter factory sees every instrument of every layer built on it (each concrete
    /// <see cref="ZabbixLayerTelemetry"/> the libraries hold, the store's and the trapper's), and every meter it sees
    /// carries its library's version. The PowerShell module's own instruments are its suite's to check
    /// (<c>SessionTelemetryTests</c>), since this project doesn't reference the module.
    /// </summary>
    [Fact]
    public void Every_instrument_the_layers_create_is_a_constant_and_every_constant_an_instrument()
    {
        using ServiceProvider services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        IMeterFactory meters = services.GetRequiredService<IMeterFactory>();
        var seen = new List<Instrument>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, _) =>
            {
                if (instrument.Meter.Scope == meters) lock (seen) seen.Add(instrument);
            },
        };
        listener.Start();

        using var api = new ZabbixApiTelemetry(meters, TimeProvider.System);
        using var tree = new ZabbixTreeTelemetry(meters);
        using var wire = new ZabbixWireTelemetry(meters);
        using var listening = new ZabbixListenerTelemetry(meters);
        using var agent = new ZabbixAgentTelemetry(meters);
        using var proxy = new Zabbix.Proxy.ZabbixProxyTelemetry(meters, null);
        using var store = new ZabbixStoreTelemetry(meters, "store", () => 0);
        var trapper = new ZabbixTrapper(Channel.CreateUnbounded<ZabbixValue>().Writer, loggers: null, time: null, meters);

        List<Type> built = [api.GetType(), tree.GetType(), wire.GetType(), listening.GetType(), agent.GetType(), proxy.GetType()];
        AssertNone(Libraries.Types.Where(type => !type.IsAbstract && typeof(ZabbixLayerTelemetry).IsAssignableFrom(type) && !built.Contains(type))
            .Select(type => $"{type.FullName} is a layer this test doesn't build"));

        HashSet<string> instruments = [.. seen.Select(instrument => instrument.Name)];
        HashSet<string> declared = [.. TelemetryNameConstants()[nameof(ZabbixTelemetryNames.Instruments)].Where(name => !name.StartsWith("zabbix.powershell.", StringComparison.Ordinal))];
        AssertNone(instruments.Except(declared).Select(name => $"{name} is created but not in ZabbixTelemetryNames.Instruments"));
        AssertNone(declared.Except(instruments).Select(name => $"ZabbixTelemetryNames.Instruments has {name}, which no layer creates"));
        AssertNone(seen.Where(instrument => string.IsNullOrEmpty(instrument.Meter.Version))
            .Select(instrument => $"{instrument.Meter.Name} (holding {instrument.Name}) carries no version"));
        GC.KeepAlive(trapper);
    }

    /// <summary>
    /// An instrumentation scope names its library and its version, so a backend tells which release emitted a span or a
    /// metric (<see cref="ActivitySource(string, string?)"/>, <see cref="MeterOptions.Version"/>). Every static
    /// <see cref="ActivitySource"/> the libraries hold carries <see cref="ZabbixLayerTelemetry.ScopeVersion"/> of its own
    /// library; and, read from the IL, no library creates a source or a meter through a form that takes no version.
    /// </summary>
    // Reads the libraries' whole call graph, which the first such test builds (10 to 17 s).
    [Trait("Category", "Slow")]
    [Fact]
    public void Every_activity_source_and_meter_the_libraries_create_carries_the_library_version()
    {
        List<string> offenders = [];
        foreach (Type type in Libraries.Types.Where(type => !type.ContainsGenericParameters))
        {
            foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(field => field.FieldType == typeof(ActivitySource)))
            {
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(type.TypeHandle);
                var source = (ActivitySource)field.GetValue(null)!;
                string? expected = ZabbixLayerTelemetry.ScopeVersion(type.Assembly);
                if (string.IsNullOrEmpty(source.Version) || source.Version != expected)
                    offenders.Add($"{type.FullName}.{field.Name} ({source.Name}) carries version '{source.Version}', not '{expected}'");
            }
        }

        foreach (MethodBase method in CallGraph.Of.Methods)
        {
            foreach ((System.Reflection.Emit.OpCode _, object operand) in CallGraph.Of.Instructions(method))
            {
                bool unversioned = operand switch
                {
                    ConstructorInfo constructor when constructor.DeclaringType == typeof(ActivitySource) => constructor.GetParameters().Length == 1,
                    ConstructorInfo constructor when constructor.DeclaringType == typeof(Meter) => constructor.GetParameters() is not [{ ParameterType: var only }] || only != typeof(MeterOptions),
                    MethodInfo { Name: "Create" } create when create.DeclaringType == typeof(MeterFactoryExtensions) => true,
                    _ => false,
                };
                if (unversioned) offenders.Add($"{Describe(method)} creates {operand} without a version");
            }
        }
        AssertNone(offenders);
    }

    /// <summary>
    /// The PublicAPI files record each public string constant with the value the library compiles, so a renamed
    /// instrument or tag is a line in review: every <c>const … = "…" -> string!</c> line names a constant that exists and
    /// holds that value, and every public string constant of a library has its line.
    /// </summary>
    [Fact]
    public void The_public_api_files_record_each_string_constant_with_its_value()
    {
        var line = new Regex("""^const (?<name>\S+) = "(?<value>[^"\\]*)" -> string!$""", RegexOptions.CultureInvariant);
        List<string> offenders = [];
        foreach (Assembly library in Libraries.All)
        {
            string folder = Path.Combine(Repository.Root, "src", Libraries.Folder(library));
            Dictionary<string, string> compiled = library.GetExportedTypes()
                .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(field => field.IsLiteral && field.FieldType == typeof(string))
                    .Select(field => (Name: $"{type.FullName!.Replace('+', '.')}.{field.Name}", Value: (string)field.GetRawConstantValue()!)))
                .Where(constant => !constant.Value.Contains('"', StringComparison.Ordinal) && !constant.Value.Contains('\\', StringComparison.Ordinal))
                .ToDictionary(constant => constant.Name, constant => constant.Value, StringComparer.Ordinal);
            Dictionary<string, string> recorded = new(StringComparer.Ordinal);
            foreach (string file in new[] { "PublicAPI.Shipped.txt", "PublicAPI.Unshipped.txt" }.Select(name => Path.Combine(folder, name)).Where(File.Exists))
            {
                foreach (string text in File.ReadLines(file))
                {
                    Match match = line.Match(text);
                    if (match.Success) recorded[match.Groups["name"].Value] = match.Groups["value"].Value;
                }
            }
            foreach ((string name, string value) in recorded)
            {
                if (!compiled.TryGetValue(name, out string? actual)) offenders.Add($"{Libraries.Folder(library)}: the PublicAPI files record {name}, which isn't a public string constant");
                else if (actual != value) offenders.Add($"{Libraries.Folder(library)}: the PublicAPI files record {name} = \"{value}\", the library compiles \"{actual}\"");
            }
            offenders.AddRange(compiled.Keys.Where(name => !recorded.ContainsKey(name)).Select(name => $"{Libraries.Folder(library)}: {name} has no line in the PublicAPI files"));
        }
        AssertNone(offenders);
    }
}
