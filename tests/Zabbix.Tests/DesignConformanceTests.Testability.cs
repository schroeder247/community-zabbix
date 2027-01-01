// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Text.RegularExpressions;
using Community.Zabbix.Tests.Conformance;

namespace Community.Zabbix.Tests;

/// <summary>
/// A fake can build what the SDK hands back (ADR 0022 §2): every public exception whose data is get-only has a public
/// constructor that sets it, and every type a client's public member returns can be created by public code, by a
/// constructor, an initializer, a subclass or a factory. A test that fakes a client then returns what the real one would,
/// and throws what it would. The fakes are subclasses or the HTTP layer, never a mocking library (§1).
/// </summary>
public sealed partial class DesignConformanceTests
{
    /// <summary>The mocking libraries a project could reference: none is used, in the samples or in the SDK's own tests.</summary>
    private static readonly string[] MockingPackages = ["Moq", "NSubstitute", "FakeItEasy", "JustMock", "Telerik.JustMock", "RhinoMocks", "Rhino.Mocks", "NMock", "Foq", "Imposter"];

    [Fact]
    public void Every_exception_with_get_only_data_has_a_public_constructor_that_sets_it()
        => AssertNone(UnsettableExceptionData(Libraries.PublicTypes));

    [Fact]
    public void The_exception_data_rule_finds_data_only_an_internal_constructor_sets()
    {
        Assert.Contains(UnsettableExceptionData([typeof(InternalDataProbeException)]),
            offender => offender.StartsWith(typeof(InternalDataProbeException).FullName + ".Code:", StringComparison.Ordinal));
        Assert.Empty(UnsettableExceptionData([typeof(ZabbixApiException), typeof(ZabbixVersionException), typeof(ZabbixNotFoundException)]));
    }

    [Fact]
    public void A_fake_builds_the_version_and_absence_exceptions_the_client_throws()
    {
        var old = new Version(7, 0);
        ZabbixApiMethod method = ZabbixApiMethods.All.First(pair => !ZabbixApiMethods.Supports(pair.Key, old)).Key;
        ZabbixVersionException thrown = Assert.Throws<ZabbixVersionException>(() => ZabbixApiMethods.EnsureSupported(method, old));

        var built = new ZabbixVersionException(method, old, ZabbixApiMethods.All[method]);
        var byId = ZabbixNotFoundException.ForId("host", 10084UL);

        Assert.Equal((thrown.Message, thrown.Method, thrown.ServerVersion, thrown.Since, thrown.RemovedIn), (built.Message, built.Method, built.ServerVersion, built.Since, built.RemovedIn));
        Assert.Equal(("host", 10084UL, (string?)null), (byId.ObjectType, byId.Id, byId.Name));
        Assert.Throws<ArgumentNullException>("serverVersion", () => new ZabbixVersionException(method, null!, ZabbixApiMethods.All[method]));
        Assert.Throws<ArgumentNullException>("field", () => new ZabbixVersionException(old, null!));
        Assert.Throws<ArgumentNullException>("serverVersion", () => new ZabbixVersionException("too old", null!, null));
    }

    [Fact]
    public void Every_type_a_client_returns_can_be_created_by_public_code()
        => AssertNone(UncreatableReturns(Libraries.PublicTypes.Where(IsClient)));

    [Fact]
    public void The_return_rule_finds_a_sealed_result_with_no_public_way_in()
    {
        Assert.Contains(UncreatableReturns([typeof(ReturnProbeClient)]), offender => offender.Contains(nameof(SealedProbeResult), StringComparison.Ordinal));
        Assert.DoesNotContain(UncreatableReturns([typeof(ReturnProbeClient)]), offender => offender.Contains(nameof(OpenProbeResult), StringComparison.Ordinal));
    }

    [Fact]
    public void No_project_in_the_samples_or_the_tests_references_a_mocking_library()
    {
        List<string> offenders = [];
        string root = Repository.Root;
        IEnumerable<string> projects = new[] { "samples", "tests" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.*proj", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(root, "Directory.*.props", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)));
        foreach (string project in projects)
        {
            foreach (Match reference in PackageInclude().Matches(File.ReadAllText(project)))
            {
                string package = reference.Groups["id"].Value;
                if (MockingPackages.Any(mocking => package.Equals(mocking, StringComparison.OrdinalIgnoreCase) || package.StartsWith(mocking + ".", StringComparison.OrdinalIgnoreCase)))
                    offenders.Add($"{Path.GetRelativePath(root, project)}: {package}");
            }
        }

        AssertNone(offenders);
    }

    /// <summary>
    /// Each public instance property of a Zabbix exception that holds data (an auto-property with no public setter) and that
    /// no public constructor stores, itself or through a constructor it chains to. A property computed from others, such as
    /// <c>IsTransient</c> from <c>Kind</c>, holds nothing of its own and is set by whatever sets those.
    /// </summary>
    internal static IEnumerable<string> UnsettableExceptionData(IEnumerable<Type> types)
    {
        foreach (Type type in types.Where(type => typeof(Exception).IsAssignableFrom(type) && !type.IsAbstract))
        {
            // A public constructor, or a public factory that returns the type (ZabbixNotFoundException.ForName), whose data
            // takes no message first and so isn't a constructor (the exception constructors' rule).
            IEnumerable<MethodBase> doors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
                .Concat<MethodBase>(type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(method => method.ReturnType == type));
            HashSet<(Module, int)> stored = [.. doors.SelectMany(door => StoredFields(door, [])).Select(field => (field.Module, field.MetadataToken))];
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length != 0 || property.SetMethod is { IsPublic: true }) continue;
                if (property.DeclaringType is not { } owner || owner.Namespace?.StartsWith("Community.Zabbix", StringComparison.Ordinal) != true) continue;
                if (owner.GetField($"<{property.Name}>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance) is not { } field) continue;
                if (!stored.Contains((field.Module, field.MetadataToken))) yield return $"{type.FullName}.{property.Name}: get-only, and no public constructor sets it";
            }
        }
    }

    /// <summary>
    /// The fields a constructor stores, with those of the constructors it chains to (<c>: this(…)</c>, <c>: base(…)</c>), or
    /// those of the type's constructors a factory calls.
    /// </summary>
    private static IEnumerable<FieldInfo> StoredFields(MethodBase constructor, HashSet<MethodBase> seen)
    {
        if (!seen.Add(constructor)) yield break;
        foreach ((System.Reflection.Emit.OpCode op, object operand) in CallGraph.Of.Instructions(constructor))
        {
            if (op == System.Reflection.Emit.OpCodes.Stfld && operand is FieldInfo field) yield return field;
            else if (op == System.Reflection.Emit.OpCodes.Newobj && constructor.IsStatic && operand is ConstructorInfo made && made.DeclaringType == constructor.DeclaringType)
            {
                foreach (FieldInfo set in StoredFields(made, seen)) yield return set;
            }
            else if (op == System.Reflection.Emit.OpCodes.Call && operand is ConstructorInfo chained && chained.DeclaringType!.IsAssignableFrom(constructor.DeclaringType))
            {
                foreach (FieldInfo inherited in StoredFields(chained, seen)) yield return inherited;
            }
        }
    }

    private static bool IsClient(Type type)
        => type.IsClass && (type.Name.EndsWith("Client", StringComparison.Ordinal) || type.Name.EndsWith("Node", StringComparison.Ordinal)
            || (type.Name.Contains("Node`", StringComparison.Ordinal) && type.IsGenericTypeDefinition));

    /// <summary>
    /// Each type a client's public method or property returns, unwrapped from tasks, sequences, collections and nullables,
    /// that public code can't create: no public constructor, no constructor a subclass can call, and no public static member
    /// of a public type that returns it.
    /// </summary>
    internal static IEnumerable<string> UncreatableReturns(IEnumerable<Type> clients)
    {
        HashSet<Type> factories = [.. Libraries.PublicTypes
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static).Select(method => method.ReturnType)
                .Concat(type.GetProperties(BindingFlags.Public | BindingFlags.Static).Select(property => property.PropertyType)))
            .Select(Definition)];
        SortedSet<string> offenders = new(StringComparer.Ordinal);
        foreach (Type client in clients)
        {
            IEnumerable<(string Member, Type Returns)> members = client.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(method => !method.IsSpecialName && method.DeclaringType != typeof(object))
                .Select(method => (method.Name, method.ReturnType))
                .Concat(client.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => (property.Name, property.PropertyType)));
            foreach ((string member, Type returns) in members)
            {
                foreach (Type result in Results(returns).Where(result => !IsCreatable(result, factories)))
                    offenders.Add($"{client.Name}.{member} returns {result.FullName ?? result.Name}: public code can't create one");
            }
        }

        return offenders;
    }

    private static Type Definition(Type type) => type.IsGenericType ? type.GetGenericTypeDefinition() : type;

    /// <summary>The SDK's own types in a return type: a BCL wrapper (a task, a list, a nullable) gives its arguments.</summary>
    private static IEnumerable<Type> Results(Type type)
    {
        if (type.IsByRef || type.IsPointer) type = type.GetElementType()!;
        if (type.IsArray) return Results(type.GetElementType()!);
        if (type.IsGenericParameter || type == typeof(void)) return [];
        if (type.Namespace?.StartsWith("Community.Zabbix", StringComparison.Ordinal) != true)
            return type.IsGenericType ? type.GetGenericArguments().SelectMany(Results) : [];
        return type.IsGenericType ? [Definition(type), .. type.GetGenericArguments().SelectMany(Results)] : [type];
    }

    private static bool IsCreatable(Type type, HashSet<Type> factories)
    {
        if (type.IsEnum || type.IsValueType || type.IsInterface || factories.Contains(type)) return true;
        const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        return type.GetConstructors(Instance).Any(constructor => constructor.IsPublic || (!type.IsSealed && (constructor.IsFamily || constructor.IsFamilyOrAssembly)));
    }

    [GeneratedRegex("""<Package(?:Reference|Version)\s+(?:Include|Update)="(?<id>[^"]+)""")]
    private static partial Regex PackageInclude();

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "A probe that breaks the rule.")]
    internal sealed class InternalDataProbeException : InvalidOperationException
    {
        internal InternalDataProbeException(int code) => Code = code;

        public int Code { get; }
    }

    internal sealed class SealedProbeResult
    {
        internal SealedProbeResult()
        {
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "A probe a subclass can create.")]
    internal class OpenProbeResult
    {
        protected OpenProbeResult()
        {
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "A probe of instance members.")]
    internal sealed class ReturnProbeClient
    {
        public Task<SealedProbeResult> SealedAsync() => Task.FromResult(new SealedProbeResult());

        public IReadOnlyList<OpenProbeResult> Open() => [];
    }
}
