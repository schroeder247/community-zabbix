// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The modules program against the SDK's public API, as an application does: no library grants them its internals,
/// and from <c>Community.Zabbix.Abstractions</c>, which does, they take only the telemetry and error-type plumbing of
/// <c>Zabbix.Diagnostics</c>, since they are a layer of the same telemetry. Read from each module's compiled metadata, so
/// generated code is held to it too.
/// </summary>
// Reads only the repository: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed class ModulePublicApiTests
{
    private const string Contracts = "Community.Zabbix.Abstractions";
    private const string Plumbing = "Community.Zabbix.Diagnostics";

    private const BindingFlags Every = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static readonly string[] Modules = ["Community.Zabbix.PowerShell", "Community.Zabbix.PowerShell.Agent", "Community.Zabbix.PowerShell.Proxy"];

    [Theory]
    [InlineData("Community.Zabbix.Api")]
    [InlineData("Community.Zabbix.Sdk")]
    [InlineData("Community.Zabbix.Wire")]
    [InlineData("Community.Zabbix.Agent")]
    [InlineData("Community.Zabbix.Proxy")]
    [InlineData("Community.Zabbix.Agent.Plugins")]
    public void A_library_grants_the_modules_none_of_its_internals(string library)
    {
        Assembly assembly = Assembly.Load(library);

        Assert.DoesNotContain(assembly.GetCustomAttributes<InternalsVisibleToAttribute>(),
            grant => grant.AssemblyName.StartsWith("Community.Zabbix.PowerShell", StringComparison.Ordinal) && !grant.AssemblyName.EndsWith(".Tests", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Community.Zabbix.PowerShell")]
    [InlineData("Community.Zabbix.PowerShell.Agent")]
    [InlineData("Community.Zabbix.PowerShell.Proxy")]
    public void A_module_takes_only_the_diagnostics_plumbing_from_the_contracts_internals(string module)
    {
        (List<string> plumbing, List<string> offenders) = InternalUses(module);

        Assert.Empty(offenders);
        if (module == "Community.Zabbix.PowerShell") Assert.Contains("Community.Zabbix.Diagnostics.ZabbixLayerTelemetry", plumbing);   // the scan sees an internal use
    }

    [Theory]
    [InlineData("Community.Zabbix.PowerShell")]
    [InlineData("Community.Zabbix.PowerShell.Agent")]
    [InlineData("Community.Zabbix.PowerShell.Proxy")]
    public void An_abstract_command_base_shows_only_parameters(string module)
    {
        // A base a command derives from is public, since a public cmdlet needs an accessible base, but it is the modules'
        // machinery and not a contract for others to derive from: no constructor outside the modules, and nothing visible
        // to a deriving type but the parameters, the engine's overrides and the dispose pattern.
        Type[] bases = [.. Assembly.Load(module).GetExportedTypes()
            .Where(type => type.IsAbstract && !type.IsInterface && typeof(System.Management.Automation.Cmdlet).IsAssignableFrom(type))];
        Assert.NotEmpty(bases);
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        List<string> offenders = [];
        foreach (Type type in bases)
        {
            offenders.AddRange(type.GetConstructors(declared).Where(Visible).Select(constructor => $"{type.Name}: constructor"));
            foreach (MemberInfo member in type.GetMembers(declared))
            {
                bool visible = member switch
                {
                    MethodInfo method => !method.IsSpecialName && Visible(method),
                    PropertyInfo property => property.GetAccessors(nonPublic: true).Any(Visible),
                    FieldInfo field => !field.IsLiteral && (field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly),
                    EventInfo add => add.AddMethod is { } adder && Visible(adder),
                    _ => false,
                };
                if (!visible || Allowed(type, member)) continue;
                offenders.Add($"{type.Name}.{member.Name}");
            }
        }

        Assert.Empty(offenders);

        static bool Visible(MethodBase method) => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

        static bool Allowed(Type type, MemberInfo member) => member switch
        {
            // A parameter, or an abstract one that each command declares with its own [Parameter] (-Name, -Id, -Session).
            PropertyInfo property => property.IsDefined(typeof(System.Management.Automation.ParameterAttribute), inherit: true)
                || property.GetMethod is { IsAbstract: true, IsPublic: true }
                || property.GetAccessors(nonPublic: true).Any(accessor => EngineOverride(accessor)),
            MethodInfo method => EngineOverride(method) || EngineInterface(type, method)
                || method.Name == nameof(IDisposable.Dispose) && method.GetParameters() is [] or [{ ParameterType.Name: nameof(Boolean) }],
            _ => false,
        };

        // The engine's own interface, which it calls on the command (IDynamicParameters.GetDynamicParameters): an explicit
        // implementation would hide it from the commands that add their own dynamic parameters (CA1033).
        static bool EngineInterface(Type type, MethodInfo method) => type.GetInterfaces()
            .Where(contract => contract.Assembly == typeof(System.Management.Automation.Cmdlet).Assembly)
            .Any(contract => type.GetInterfaceMap(contract).TargetMethods.Contains(method));

        // An override of a member the engine's Cmdlet or PSCmdlet declares (BeginProcessing, ProcessRecord, ...).
        static bool EngineOverride(MethodInfo method)
            => method.GetBaseDefinition().DeclaringType is { } origin && origin.Assembly == typeof(System.Management.Automation.Cmdlet).Assembly;
    }

    [Theory]
    [InlineData("Community.Zabbix.PowerShell")]
    [InlineData("Community.Zabbix.PowerShell.Agent")]
    [InlineData("Community.Zabbix.PowerShell.Proxy")]
    public void A_property_named_Key_on_a_record_a_module_writes_is_an_item_key(string module)
    {
        // One name, one type (SD03): a key read from the server or sent to it is a ZabbixItemKey, as ZabbixItem.Key is; a
        // handler's name, which is not a key, is named KeyName.
        string[] offenders = [.. Assembly.Load(module).GetExportedTypes()
            .Where(type => !typeof(System.Management.Automation.Cmdlet).IsAssignableFrom(type))
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(property => property.Name == "Key" && (Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType) != typeof(ZabbixItemKey))
                .Select(property => $"{type.Name}.Key: {property.PropertyType.Name}"))];

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_object_a_command_writes_can_be_disposed_by_a_method_of_its_own()
    {
        // (Get-ZbxContext).Dispose() closed the runspace's context and left it in place, so the next Connect-ZbxServer
        // failed with ObjectDisposedException; a session disposed this way stayed listed. Each is closed by its command
        // (Disconnect-ZbxServer, Stop-ZbxSession, ...), and its IDisposable is the module's, implemented explicitly. A
        // job is the exception: Job.Dispose is the engine's contract, which Remove-Job calls, and the job repository lists it.
        Type[] written = [.. ModuleUnderTest.AllCmdlets
            .SelectMany(type => type.GetCustomAttributes<System.Management.Automation.OutputTypeAttribute>(true))
            .SelectMany(output => output.Type)
            .Select(name => name.Type)
            .OfType<Type>()
            .Distinct()];
        string[] offenders = [.. written
            .Where(type => !type.IsSubclassOf(typeof(System.Management.Automation.Job)))
            .Where(type => type.GetMethod("Dispose", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes) is not null
                || type.GetMethod("DisposeAsync", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes) is not null)
            .Select(type => type.FullName!)];

        Assert.Empty(offenders);
        Assert.Contains(typeof(ZabbixContext), written);
        Assert.Contains(typeof(ZabbixConnection), written);
        Assert.Contains(typeof(Commands.ZabbixWatchJob), written);
        Assert.Contains(typeof(Commands.ZabbixAgentSession), written);
        Assert.Contains(typeof(Commands.ZabbixActiveProxySession), written);
        Assert.Contains(typeof(Commands.ZabbixPassiveProxySession), written);
    }

    /// <summary>
    /// ADR 0023, section 2: what a script can do, a C# program can do with the same calls, so the logic of a module type
    /// that names nothing of PowerShell belongs in the SDK. A type declared in a module names a type of
    /// <c>System.Management.Automation</c> or a cmdlet, in its base, its interfaces, its attributes or a member's signature
    /// (a nested type counts for the type it is nested in), or it is on the reviewed list with its reason.
    /// </summary>
    [Theory]
    [InlineData("Community.Zabbix.PowerShell")]
    [InlineData("Community.Zabbix.PowerShell.Agent")]
    [InlineData("Community.Zabbix.PowerShell.Proxy")]
    public void A_module_type_names_powershell_or_is_reviewed(string module)
    {
        string[] offenders = [.. Assembly.Load(module).GetTypes()
            .Where(type => type.DeclaringType is null && !type.IsDefined(typeof(CompilerGeneratedAttribute), false) && !type.Name.StartsWith('<'))
            .Where(type => !NamesPowerShell(type))
            .Select(type => type.FullName!)
            .Where(name => !NotPowerShell.ContainsKey(name))
            .Order(StringComparer.Ordinal)];

        Assert.True(offenders.Length == 0, string.Join('\n', offenders));
    }

    [Fact]
    public void The_reviewed_list_names_only_module_types_that_name_nothing_of_powershell()
    {
        Type[] types = [.. Modules.SelectMany(module => Assembly.Load(module).GetTypes())];

        Assert.All(NotPowerShell.Keys, name => Assert.False(types.FirstOrDefault(type => type.FullName == name) is not { } type || NamesPowerShell(type), name));
    }

    // The module types that name nothing of PowerShell and stay in a module, each with its reason.
    private const string ShellForm = "the YAML and XML forms of a configuration document, which the SDK leaves to the module (ADR 0023, section 2): the SDK reads JSON only";
    private const string GeneratedCommands = "the generated commands' registry of API objects: how a command turns a name or a piped object into an id, and completes names";
    private const string ModuleLoading = "the module's own assembly loading in a PowerShell process that other modules share";
    private const string ShellTelemetry = "the PowerShell layer's own log events, spans and metrics, around commands and scriptblock handlers";

    private static readonly Dictionary<string, string> NotPowerShell = new(StringComparer.Ordinal)
    {
        ["Community.Zabbix.PowerShell.ZabbixSearchTerm`1"] = "a Get- command's search parameter as its base reads it: the wire field, the patterns written and the field's values on a read object, which -like matching (ZabbixNamePattern) checks here; the SDK's own search is the query's Contains",
        ["Community.Zabbix.PowerShell.ZabbixParts"] = "the generated commands' table of which request records send the part a reply holds, by which a parameter takes a part read back; a C# program copies the members it wants",
        ["Community.Zabbix.PowerShell.ZabbixIdValues"] = "the generated commands' bridge from the SDK's typed ids to the module's numbers (ADR 0034): the module's ids stay plain numbers",
        ["Community.Zabbix.PowerShell.Commands.ZabbixConfigurationElement"] = ShellForm,
        ["Community.Zabbix.PowerShell.Commands.ZabbixConfigurationText"] = ShellForm,
        ["Community.Zabbix.PowerShell.Commands.ZabbixDocumentSecrets"] = ShellForm + "; a JSON document is redacted by the SDK's ZabbixConfigurationDocument",
        ["Community.Zabbix.PowerShell.Commands.ZabbixEndpoint"] = "Connect-ZbxServer's checks of the URL typed, before the SDK's own rule (ZabbixClientOptions.GetApiEndpoint)",
        ["Community.Zabbix.PowerShell.Commands.ZabbixProxyRegistrations"] = "what a proxy session's scriptblocks are registered as, the one task handler and the data providers by name: both kinds of proxy session hold them the same way",
        ["Community.Zabbix.PowerShell.Sessions.ZabbixEndRequest"] = "a runspace's word that its process was asked to end (SIGTERM), which Wait-ZbxSession takes and every later wait in the runspace reads: an application has IHostApplicationLifetime for this, and a script has only the module",
        ["Community.Zabbix.PowerShell.ZabbixBuilderDefaults"] = "what a New- helper fills in when its parameters are left out, as Zabbix's own form does; a C# program names each field of the request it sends, or builds an interface with the SDK's ZabbixInterface",
        ["Community.Zabbix.PowerShell.Commands.ZabbixTagCommandText"] = "the tag commands' text for -WhatIf and their messages",
        ["Community.Zabbix.PowerShell.Diagnostics.ZabbixHandlerOperation"] = ShellTelemetry,
        ["Community.Zabbix.PowerShell.Diagnostics.ZabbixPowerShellLog"] = ShellTelemetry,
        ["Community.Zabbix.PowerShell.Diagnostics.ZabbixPowerShellTelemetry"] = ShellTelemetry,
        ["Community.Zabbix.PowerShell.Sessions.ZabbixSessionComponent"] = "the agent or proxy a session runs: the seam the agent and proxy modules build their sessions on",
        ["Community.Zabbix.PowerShell.ZabbixBrowser"] = "hands a page to the user's browser, as Start-Process does",
        ["Community.Zabbix.PowerShell.ZabbixContracts"] = "the SDK's JSON contract of a type, looked up for the generated commands and the binders",
        ["Community.Zabbix.PowerShell.Commands.ZabbixUserMacroGlobalShape"] = GeneratedCommands + "; this one reads a user macro command's global macros, which have ids of their own",
        ["Community.Zabbix.PowerShell.ZabbixEntities"] = GeneratedCommands,
        ["Community.Zabbix.PowerShell.ZabbixEntityShape"] = GeneratedCommands,
        ["Community.Zabbix.PowerShell.ZabbixEntityShape`1"] = GeneratedCommands,
        ["Community.Zabbix.PowerShell.ZabbixEntityShape`4"] = GeneratedCommands,
        ["Community.Zabbix.PowerShell.ZabbixMainInterface"] = "the generated New- commands' interface when -Interface is not given: the host's main one of the type the item needs, as the frontend picks it",
        ["Community.Zabbix.PowerShell.ZabbixModuleDependencies"] = ModuleLoading,
        ["Community.Zabbix.PowerShell.ZabbixModuleLoadContext"] = ModuleLoading,
        ["Community.Zabbix.PowerShell.ZabbixModulePlatformAssemblies"] = ModuleLoading,
        ["Community.Zabbix.PowerShell.ZabbixNamedValues"] = "the shell's names for two free-text wire fields, map colors and widget types, which a parameter takes",
        ["Community.Zabbix.PowerShell.ZabbixParameterException"] = "a command argument that can't be used, with the error id a script switches on",
        ["Community.Zabbix.PowerShell.ZabbixParameterSets"] = "the parameter set names the generated commands share",
        ["Community.Zabbix.PowerShell.ZabbixWireLinks"] = "the TLS files a wire command or a session reads, opened for its calls and released when they end",
        ["Community.Zabbix.PowerShell.ZabbixWireNames"] = "the names the shell shows an unmodelled wire field by",
    };

    private static bool NamesPowerShell(Type type) => PowerShellTypes.Value.Contains(type);

    // The types a command shows a script: what it writes ([OutputType]) and the types of its members, its parameters'
    // types and the interfaces it implements. A type a command shows is PowerShell's surface, whatever it names.
    private static readonly Lazy<HashSet<Type>> Surfaces = new(() =>
    {
        HashSet<Type> shown = [.. Modules.SelectMany(module => Assembly.Load(module).GetTypes())
            .Where(type => typeof(System.Management.Automation.Cmdlet).IsAssignableFrom(type))
            .SelectMany(command => command.GetCustomAttributes<System.Management.Automation.OutputTypeAttribute>(true)
                .SelectMany(output => output.Type).Select(name => name.Type).OfType<Type>()
                .Concat(command.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.PropertyType))
                .Concat(command.GetInterfaces()))
            .SelectMany(Unwrapped)];
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (Type member in shown.Where(type => Modules.Contains(type.Assembly.GetName().Name)).ToArray()
                .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)).Select(property => property.PropertyType).SelectMany(Unwrapped))
            {
                grew |= shown.Add(member);
            }
        }
        return shown;
    });

    // The module types that name PowerShell: those whose declaration or code names a type of System.Management.Automation
    // or a cmdlet, or a module type that does (the pipeline's queue names its writes, which name the error record they
    // write); a base type whose derived type does; and a type a command shows a script (Surfaces).
    private static readonly Lazy<HashSet<Type>> PowerShellTypes = new(() =>
    {
        Type[] types = [.. Modules.SelectMany(module => Assembly.Load(module).GetTypes()).Where(type => type.DeclaringType is null)];
        IEnumerable<Type> Nested(Type outer) => outer.GetNestedTypes(Every).SelectMany(Nested).Prepend(outer);
        Dictionary<Type, Type[]> names = types.ToDictionary(type => type, type => Nested(type).SelectMany(member => Named(member).Concat(Used(member))).Select(Outermost).Distinct().ToArray());
        HashSet<Type> found = [.. types.Where(type => Surfaces.Value.Contains(type) || names[type].Any(IsPowerShell))];
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (Type type in types.Where(type => !found.Contains(type)))
            {
                if (names[type].Any(found.Contains) || types.Any(derived => found.Contains(derived) && (derived.IsSubclassOf(type) || derived.GetInterfaces().Any(implemented => Outermost(implemented.IsGenericType ? implemented.GetGenericTypeDefinition() : implemented) == type))))
                    grew |= found.Add(type);
            }
        }
        return found;
    });

    private static Type Outermost(Type type) => type.DeclaringType is { } outer && !type.IsGenericParameter ? Outermost(outer) : type;

    // The types a type's code reads, from its methods' IL: each method, field and type token's type.
    private static IEnumerable<Type> Used(Type type)
    {
        const BindingFlags declared = Every | BindingFlags.DeclaredOnly;
        foreach (MethodBase method in type.GetMethods(declared).Cast<MethodBase>().Concat(type.GetConstructors(declared)))
        {
            byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
            if (il is null) continue;
            for (int at = 0; at < il.Length;)
            {
                System.Reflection.Emit.OpCode code = il[at] == 0xFE ? TwoByte[il[at + 1]] : OneByte[il[at]];
                at += code.Size;
                if (code.OperandType is System.Reflection.Emit.OperandType.InlineMethod or System.Reflection.Emit.OperandType.InlineField
                    or System.Reflection.Emit.OperandType.InlineType or System.Reflection.Emit.OperandType.InlineTok
                    && Resolve(method, BitConverter.ToInt32(il, at)) is { } member)
                {
                    foreach (Type used in Unwrapped(member is Type named ? named : member.DeclaringType ?? typeof(object))) yield return used;
                }
                at += code.OperandType switch
                {
                    System.Reflection.Emit.OperandType.InlineNone => 0,
                    System.Reflection.Emit.OperandType.ShortInlineBrTarget or System.Reflection.Emit.OperandType.ShortInlineI or System.Reflection.Emit.OperandType.ShortInlineVar => 1,
                    System.Reflection.Emit.OperandType.InlineVar => 2,
                    System.Reflection.Emit.OperandType.InlineI8 or System.Reflection.Emit.OperandType.InlineR => 8,
                    System.Reflection.Emit.OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, at)),
                    _ => 4,
                };
            }
        }
    }

    private static MemberInfo? Resolve(MethodBase method, int token)
    {
        try
        {
            return method.Module.ResolveMember(token,
                method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : null,
                method.IsGenericMethod ? method.GetGenericArguments() : null);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static readonly Dictionary<byte, System.Reflection.Emit.OpCode> OneByte = Codes(twoByte: false);
    private static readonly Dictionary<byte, System.Reflection.Emit.OpCode> TwoByte = Codes(twoByte: true);

    private static Dictionary<byte, System.Reflection.Emit.OpCode> Codes(bool twoByte)
        => typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => (System.Reflection.Emit.OpCode)field.GetValue(null)!)
            .Where(code => (code.Size == 2) == twoByte)
            .ToDictionary(code => (byte)(code.Value & 0xFF));

    // The types a type names outside its code: its base and interfaces, its attributes and its members' signatures.
    private static IEnumerable<Type> Named(Type type)
    {
        const BindingFlags declared = Every | BindingFlags.DeclaredOnly;
        IEnumerable<Type> named = [.. type.GetInterfaces(), .. type.GetCustomAttributesData().Select(attribute => attribute.AttributeType)];
        if (type.BaseType is { } baseType) named = named.Append(baseType);
        foreach (FieldInfo field in type.GetFields(declared)) named = named.Append(field.FieldType).Concat(field.GetCustomAttributesData().Select(attribute => attribute.AttributeType));
        foreach (PropertyInfo property in type.GetProperties(declared)) named = named.Append(property.PropertyType).Concat(property.GetCustomAttributesData().Select(attribute => attribute.AttributeType));
        foreach (MethodBase method in type.GetMethods(declared).Cast<MethodBase>().Concat(type.GetConstructors(declared)))
        {
            named = named.Concat(method.GetParameters().Select(parameter => parameter.ParameterType));
            if (method is MethodInfo { ReturnType: var returned }) named = named.Append(returned);
        }
        return named.SelectMany(Unwrapped);
    }

    // A type and the types it is made of: an array's element, a generic's arguments.
    private static IEnumerable<Type> Unwrapped(Type type)
    {
        if (type.HasElementType) return Unwrapped(type.GetElementType()!);
        return type.IsGenericType ? type.GetGenericArguments().SelectMany(Unwrapped).Prepend(type.GetGenericTypeDefinition()) : [type];
    }

    private static bool IsPowerShell(Type type)
        => type.Assembly.GetName().Name == "System.Management.Automation" || typeof(System.Management.Automation.Cmdlet).IsAssignableFrom(type);

    // Every type and member of Community.Zabbix.Abstractions the module references that a caller outside the family could not:
    // a type that is not visible, or a member whose every overload is neither public nor protected.
    private static (List<string> Plumbing, List<string> Offenders) InternalUses(string module)
    {
        Assembly contracts = Assembly.Load(Contracts);
        using FileStream file = File.OpenRead(Assembly.Load(module).Location);
        using var image = new PEReader(file);
        MetadataReader metadata = image.GetMetadataReader();
        var plumbing = new List<string>();
        var offenders = new List<string>();

        void Note(Type type, string what) => (type.Namespace == Plumbing ? plumbing : offenders).Add(what);

        foreach (TypeReferenceHandle handle in metadata.TypeReferences)
        {
            if (Resolve(metadata, handle, contracts) is { IsVisible: false } type)
                Note(type, type.FullName!);
        }
        foreach (MemberReferenceHandle handle in metadata.MemberReferences)
        {
            MemberReference member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference || Resolve(metadata, (TypeReferenceHandle)member.Parent, contracts) is not { } type) continue;
            string name = metadata.GetString(member.Name);
            MemberInfo[] candidates = type.GetMember(name, Every);
            if (candidates.Length > 0 && !candidates.Any(IsReachable))
                Note(type, type.FullName + "." + name);
        }
        return (plumbing, offenders);
    }

    // The type a reference names, when it is one of Zabbix.Abstractions'.
    private static Type? Resolve(MetadataReader metadata, TypeReferenceHandle handle, Assembly contracts)
    {
        TypeReference reference = metadata.GetTypeReference(handle);
        string name = metadata.GetString(reference.Name);
        switch (reference.ResolutionScope.Kind)
        {
            case HandleKind.TypeReference:
                return Resolve(metadata, (TypeReferenceHandle)reference.ResolutionScope, contracts)?.GetNestedType(name, Every);
            case HandleKind.AssemblyReference:
                AssemblyReference scope = metadata.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope);
                if (metadata.GetString(scope.Name) != Contracts) return null;
                string space = metadata.GetString(reference.Namespace);
                return contracts.GetType(space.Length == 0 ? name : space + "." + name, throwOnError: false);
            default:
                return null;
        }
    }

    private static bool IsReachable(MemberInfo member) => member switch
    {
        MethodBase method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly,
        FieldInfo field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly,
        PropertyInfo property => property.GetAccessors(nonPublic: true).Any(IsReachable),
        EventInfo @event => @event.AddMethod is { } add && IsReachable(add),
        Type nested => nested.IsVisible,
        _ => true,
    };
}
