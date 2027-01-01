// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Community.Zabbix.Tests.Conformance;

namespace Community.Zabbix.Tests;

/// <summary>
/// Platform-specific code (docs/design/decisions.md, "Platform-specific code is annotated, guarded and answered"). CA1416
/// makes a caller guard every API that carries a platform, but a P/Invoke carries none until it is given one, so every
/// P/Invoke must sit in a type that names its platforms. The platform attributes on the public surface are the ones
/// <c>Conformance/platform-surface.txt</c> declares, so one is never added or lost unseen, as <c>PublicAPI.Unshipped.txt</c>
/// declares the signatures. And nothing turns the platform rules off: no pragma, suppression, <c>NoWarn</c> or severity
/// below error. The analyzers probe holds that CA1416 fails a library's build (<c>Platforms.cs</c>).
/// </summary>
public sealed partial class DesignConformanceTests
{
    private static readonly string[] PlatformRules = ["CA1416", "CA1418", "CA1422"];
    private static readonly string[] CodeFolders = ["src", "samples", "tests", "tools"];

    [Fact]
    public void Every_platform_call_names_the_platforms_it_runs_on()
        => AssertNone(UnplatformedCalls(Libraries.Types));

    [Fact]
    public void The_platform_call_rule_finds_a_platform_call_with_no_platform()
    {
        // A P/Invoke the way a library would declare one, with no platform on it, its type or its assembly.
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("PlatformCallProbe"), AssemblyBuilderAccess.Run);
        TypeBuilder type = assembly.DefineDynamicModule("PlatformCallProbe").DefineType("PlatformCallProbe", TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.Abstract);
        type.DefinePInvokeMethod("getpid", "libc", MethodAttributes.Static | MethodAttributes.PinvokeImpl, CallingConventions.Standard, typeof(int), Type.EmptyTypes,
            CallingConvention.Winapi, CharSet.Auto);
        Type created = type.CreateType();

        Assert.Equal(["PlatformCallProbe.getpid: a P/Invoke with no [SupportedOSPlatform] or [UnsupportedOSPlatform] on it or its types, and no [SupportedOSPlatform] on its assembly"],
            UnplatformedCalls([created]));
        Assert.Empty(UnplatformedCalls([typeof(Items.ZabbixWindowsCalls), typeof(Items.ZabbixUnixCalls), typeof(Items.ZabbixMacCalls)]));
    }

    [Fact]
    public void The_platforms_on_the_public_surface_are_the_ones_declared()
    {
        // A change declares itself in the file, sorted, one attribute a line, as PublicAPI.Unshipped.txt declares a signature.
        string file = Path.Combine(Repository.Root, "tests", "Zabbix.Tests", "Conformance", "platform-surface.txt");
        string[] declared = [.. File.ReadAllLines(file).Where(line => line.Length > 0 && !line.StartsWith('#'))];

        Assert.Equal(declared, PlatformSurface(Libraries.All));
    }

    [Fact]
    public void Nothing_turns_the_platform_rules_off()
        => AssertNone(PlatformRuleSuppressions(Repository.Root));

    [Fact]
    public void The_platform_rule_check_finds_a_pragma_a_suppression_a_no_warn_and_a_severity()
    {
        // Each id is split here, so this file is not one of what the check finds in the repository.
        string root = Directory.CreateTempSubdirectory("zbx-platform-rules-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src", "Probe"));
            File.WriteAllLines(Path.Combine(root, "src", "Probe", "Probe.cs"),
                ["#pragma warning disable CA" + "1416", "[SuppressMessage(\"Interoperability\", \"CA" + "1422:Validate platform compatibility\")]"]);
            File.WriteAllText(Path.Combine(root, "src", "Probe", "Probe.csproj"), "<Project><PropertyGroup><NoWarn>$(NoWarn);CA" + "1418</NoWarn></PropertyGroup></Project>");
            File.WriteAllLines(Path.Combine(root, ".editorconfig"),
                ["[*.cs]", "dotnet_diagnostic.CA" + "1416.severity = warning", "dotnet_analyzer_diagnostic.category-Interoperability.severity = none", "dotnet_diagnostic.CA" + "1422.severity = error"]);

            Assert.Equal(5, PlatformRuleSuppressions(root).Count());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Every P/Invoke (a method marked <c>pinvokeimpl</c>: a <c>[DllImport]</c>, or the stub <c>[LibraryImport]</c>
    /// generates) whose method and declaring types carry no platform attribute, and whose assembly names no supported
    /// platform: a deny list on the assembly, such as <c>browser</c>, says nothing about the systems it does run on.
    /// </summary>
    private static IEnumerable<string> UnplatformedCalls(IEnumerable<Type> types)
    {
        foreach (Type type in types)
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
            {
                if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0) continue;
                bool named = method.IsDefined(typeof(SupportedOSPlatformAttribute), inherit: false) || method.IsDefined(typeof(UnsupportedOSPlatformAttribute), inherit: false);
                for (Type? declaring = type; declaring is not null && !named; declaring = declaring.DeclaringType)
                    named = declaring.IsDefined(typeof(SupportedOSPlatformAttribute), inherit: false) || declaring.IsDefined(typeof(UnsupportedOSPlatformAttribute), inherit: false);
                if (named || type.Assembly.IsDefined(typeof(SupportedOSPlatformAttribute))) continue;
                yield return $"{type.FullName}.{method.Name}: a P/Invoke with no [SupportedOSPlatform] or [UnsupportedOSPlatform] on it or its types, and no [SupportedOSPlatform] on its assembly";
            }
        }
    }

    /// <summary>
    /// The platform attributes (every <see cref="OSPlatformAttribute"/>: supported, unsupported, obsoleted, and the guards)
    /// on the libraries' assemblies, public types and the members a caller outside can reach, one sorted line each:
    /// <c>Community.Zabbix.Wire: [UnsupportedOSPlatform("browser")]</c>.
    /// </summary>
    private static IEnumerable<string> PlatformSurface(IEnumerable<Assembly> libraries)
    {
        var lines = new List<string>();
        foreach (Assembly library in libraries)
        {
            lines.AddRange(Platforms(library.GetCustomAttributesData()).Select(attribute => $"{library.GetName().Name}: {attribute}"));
            foreach (Type type in library.GetExportedTypes())
            {
                lines.AddRange(Platforms(type.GetCustomAttributesData()).Select(attribute => $"{type.FullName}: {attribute}"));
                foreach (MemberInfo member in type.GetMembers(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance).Where(Reachable))
                    lines.AddRange(Platforms(member.GetCustomAttributesData()).Select(attribute => $"{type.FullName}.{member.Name}: {attribute}"));
            }
        }
        lines.Sort(StringComparer.Ordinal);
        return lines;

        static IEnumerable<string> Platforms(IEnumerable<CustomAttributeData> attributes)
            => attributes.Where(attribute => attribute.AttributeType.IsSubclassOf(typeof(OSPlatformAttribute)))
                .Select(attribute => $"[{attribute.AttributeType.Name[..^"Attribute".Length]}(\"{attribute.ConstructorArguments[0].Value}\")]");
    }

    // A member a caller outside the library can reach: public, or protected on a type it can derive from.
    private static bool Reachable(MemberInfo member) => member switch
    {
        MethodBase method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly,
        FieldInfo field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly,
        PropertyInfo property => property.GetAccessors(nonPublic: true).Any(accessor => Reachable(accessor)),
        EventInfo @event => @event.AddMethod is { } add && Reachable(add),
        Type nested => nested.IsNestedPublic || nested.IsNestedFamily || nested.IsNestedFamORAssem,
        _ => false,
    };

    /// <summary>
    /// What would turn CA1416, CA1418 or CA1422 off anywhere in the repository's code and build: a pragma or a
    /// <c>SuppressMessage</c> in a source file, a <c>NoWarn</c> or <c>WarningsNotAsErrors</c> in a project, props or
    /// targets file, and an <c>.editorconfig</c> severity other than <c>error</c> for the rule or its category.
    /// </summary>
    private static IEnumerable<string> PlatformRuleSuppressions(string root)
    {
        string rules = string.Join('|', PlatformRules);
        var pragma = new Regex(@"#pragma\s+warning\s+disable\b[^\r\n]*\b(" + rules + @")\b");
        var suppression = new Regex(@"SuppressMessage\s*\([^)]*""(" + rules + @")\b");
        var noWarn = new Regex(@"<(NoWarn|WarningsNotAsErrors)>[^<]*\b(" + rules + @")\b");
        var severity = new Regex(@"^\s*dotnet_(diagnostic\.(" + rules + @")|analyzer_diagnostic\.category-interoperability)\.severity\s*=\s*(?<severity>\w+)", RegexOptions.IgnoreCase);
        IEnumerable<string> files = Directory.EnumerateFiles(root).Concat(CodeFolders.Select(folder => Path.Combine(root, folder)).Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)));
        foreach (string path in files)
        {
            string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "bin" or "obj")) continue;
            string extension = Path.GetExtension(path);
            if (extension == ".cs")
            {
                foreach (string line in File.ReadLines(path))
                {
                    if (pragma.IsMatch(line) || suppression.IsMatch(line)) yield return $"{relative}: {line.Trim()}";
                }
            }
            else if (extension is ".csproj" or ".props" or ".targets")
            {
                foreach (Match match in noWarn.Matches(File.ReadAllText(path))) yield return $"{relative}: {match.Value}";
            }
            else if (Path.GetFileName(path) == ".editorconfig")
            {
                foreach (string line in File.ReadLines(path))
                {
                    if (severity.Match(line) is { Success: true } found && !string.Equals(found.Groups["severity"].Value, "error", StringComparison.OrdinalIgnoreCase))
                        yield return $"{relative}: {line.Trim()}";
                }
            }
        }
    }
}
