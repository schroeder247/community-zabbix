// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Reflection;
using System.Security;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>Structural invariants of the module, over every compiled cmdlet: a test, not prose, holds each one.</summary>
public sealed partial class ModuleShapeTests
{
    private static readonly Type[] Cmdlets = [.. ModuleUnderTest.AllCmdlets];

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void The_manifest_exports_exactly_the_compiled_cmdlets(string module)
    {
        ModuleUnderTest under = ModuleUnderTest.Named(module);
        Hashtable manifest = ReadManifest(under.Manifest);
        Type[] cmdlets = [.. under.Cmdlets];

        string[] compiled = [.. cmdlets.Select(type => type.GetCustomAttribute<CmdletAttribute>()!).Select(c => $"{c.VerbName}-{c.NounName}").Order(StringComparer.Ordinal)];
        string[] aliases = [.. cmdlets.SelectMany(type => type.GetCustomAttribute<AliasAttribute>()?.AliasNames ?? []).Order(StringComparer.Ordinal)];

        Assert.NotEmpty(compiled);
        Assert.Equal(compiled, Strings(manifest["CmdletsToExport"]).Order(StringComparer.Ordinal));
        Assert.Equal(aliases, Strings(manifest["AliasesToExport"]).Order(StringComparer.Ordinal));
        Assert.Equal(Path.GetFileName(under.Assembly.Location), manifest["RootModule"]);
        Assert.Empty(Strings(manifest["FunctionsToExport"]));
        Assert.Empty(Strings(manifest["VariablesToExport"]));
    }

    [Fact]
    public void The_three_modules_split_the_commands_between_them()
    {
        // ADR 0003: every cmdlet in exactly one module; the agent and proxy commands are not in Zabbix.
        string[] all = [.. Cmdlets.Select(type => type.GetCustomAttribute<CmdletAttribute>()!).Select(c => $"{c.VerbName}-{c.NounName}")];

        Assert.Equal(all.Length, all.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal((325, 9, 21), (ModuleUnderTest.Zabbix.Cmdlets.Count(), ModuleUnderTest.Agent.Cmdlets.Count(), ModuleUnderTest.Proxy.Cmdlets.Count()));
    }

    [Fact]
    public void Importing_the_modules_adds_no_type_accelerator()
    {
        // ADR 0021 §2: a script casts with the full name ([Community.Zabbix.Requests.ZabbixHostCreateRequest]). An
        // accelerator is process-wide state that outlives the module, added through an engine type that isn't public API.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("""
            [psobject].Assembly.GetType('System.Management.Automation.TypeAccelerators')::Get.GetEnumerator() |
                Where-Object { $_.Value.Namespace -like 'Community.Zabbix*' } | ForEach-Object Key
            """);

        Assert.Empty(run.Errors);
        Assert.Empty(run.Output);
    }

    [Fact]
    public void The_readmes_count_the_cmdlets_each_module_exports()
    {
        // The numbers a reader sees first: the module README's table and total, its reference-page count, and the
        // feature list's headings.
        int[] counts = [ModuleUnderTest.Zabbix.Cmdlets.Count(), ModuleUnderTest.Agent.Cmdlets.Count(), ModuleUnderTest.Proxy.Cmdlets.Count()];
        string module = File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "docs", "design", "powershell-module.md"));
        string features = File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "docs", "reference", "features.md"));
        string[] names = ["Community.Zabbix", "Community.Zabbix.Agent", "Community.Zabbix.Proxy"];

        int[] moduleTable = [.. names.Select(name => int.Parse(Regex.Match(module, $@"\| `{Regex.Escape(name)}` \|[^|\n]*\| (\d+) \|").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))];
        int[] featureHeadings = [.. names.Select(name => int.Parse(Regex.Match(features, $@"### `{Regex.Escape(name)}` \((\d+) cmdlets\)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))];
        int total = int.Parse(Regex.Match(module, @"the three export (\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Match pages = Regex.Match(module, @"\((\d+), (\d+) and (\d+) pages");

        Assert.Equal(counts, moduleTable);
        Assert.Equal(counts, featureHeadings);
        Assert.Equal(counts.Sum(), total);
        int[] pageCounts = [.. pages.Groups.Values.Skip(1).Select(group => int.Parse(group.Value, System.Globalization.CultureInfo.InvariantCulture))];
        Assert.Equal(counts, pageCounts);
    }

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void Every_parameter_alias_binds_what_a_name_cannot(string module)
    {
        // An alias is permanent API from 1.0 on, so only the ones that do work are kept (docs/design/powershell-binding.md,
        // "Parameter names and aliases"): -Id on a hand-written command's -InputObject (the generated Set- and Remove- take
        // a real -Id, as Get- does), a piped object's own <Concept>Id property (Get-ZbxHost |
        // Get-ZbxItem binds HostId), the spelling of a name that would hide a PSCmdlet member (-Host), the name host-like
        // objects share for one field (-Name, -DisplayName) and the names their read records give it (HostName, VisibleName),
        // which a row exported from Get-ZbxHost carries, the name a part read back carries a New- helper's field by (a
        // dashboard page's Widgets for -Widget), and PowerShell's own path and computer aliases. Never a former
        // spelling: a plural id list, a *Raw twin, a mechanical capitalisation.
        string[] shared = ["Id", "Host", "Name", "DisplayName", "HostName", "VisibleName", "ComputerName", "PSPath", "LP", "Path", "FullName", "LiteralPath"];
        var pipelineId = new Regex("^[A-Z][A-Za-z0-9]*Id$");
        HashSet<string> readBack = [.. BuilderPipelineTests.PartsReadBack.SelectMany(row => typeof(ZabbixHost).Assembly.GetType(row.Data.Item2, throwOnError: true)!.GetProperties().Select(member => row.Data.Item1 + " " + member.Name))];
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("""
            $common = [System.Management.Automation.Cmdlet]::CommonParameters + [System.Management.Automation.Cmdlet]::OptionalCommonParameters
            foreach ($c in Get-Command -Module $module -CommandType Cmdlet) {
                foreach ($p in $c.Parameters.Values) { if ($p.Name -notin $common) { foreach ($a in $p.Aliases) { "$($c.Name) -$($p.Name) -$a" } } }
            }
            """, new Dictionary<string, object?> { ["module"] = module });

        Assert.Empty(run.Errors);
        string[] former = [.. run.Output.Select(o => o.ToString()).Where(line =>
        {
            string alias = line[(line.LastIndexOf(" -", StringComparison.Ordinal) + 2)..];
            return !shared.Contains(alias, StringComparer.Ordinal) && !pipelineId.IsMatch(alias) && !readBack.Contains(line[..line.IndexOf(' ', StringComparison.Ordinal)] + " " + alias);
        })];
        Assert.Empty(former);
    }

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void Importing_the_manifest_exposes_exactly_the_compiled_cmdlets_and_their_aliases(string module)
    {
        using Shell shell = Shell.Open();
        Type[] cmdlets = [.. ModuleUnderTest.Named(module).Cmdlets];

        Run run = shell.Invoke("Get-Command -Module $module | ForEach-Object Name", new Dictionary<string, object?> { ["module"] = module });

        string[] expected = [.. cmdlets.Select(type => type.GetCustomAttribute<CmdletAttribute>()!).Select(c => $"{c.VerbName}-{c.NounName}")
            .Concat(cmdlets.SelectMany(type => type.GetCustomAttribute<AliasAttribute>()?.AliasNames ?? [])).Order(StringComparer.Ordinal)];
        Assert.Equal(expected, run.Output.Select(o => (string)o.BaseObject).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void Every_manifest_carries_the_package_version_and_a_sibling_requires_Zabbix(string module)
    {
        // ADR 0003: the build writes the version (ManifestVersion). ModuleVersion is Directory.Build.props' VersionPrefix, a
        // prerelease carries its VersionSuffix without the dots as PSData.Prerelease (alpha.1 is alpha1) and a release none,
        // no command is an experimental feature, and Community.Zabbix.Agent/Community.Zabbix.Proxy load Community.Zabbix first.
        Hashtable manifest = ReadManifest(ModuleUnderTest.Named(module).Manifest);
        Hashtable data = (Hashtable)((Hashtable)manifest["PrivateData"]!)["PSData"]!;
        string props = File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "Directory.Build.props"));
        string prefix = Regex.Match(props, "<VersionPrefix>([^<]*)</VersionPrefix>").Groups[1].Value.Trim();
        string suffix = Regex.Match(props, "<VersionSuffix>([^<]*)</VersionSuffix>").Groups[1].Value.Trim();

        Assert.NotEmpty(prefix);
        Assert.Equal(prefix, manifest["ModuleVersion"]);
        if (suffix.Length == 0) Assert.False(data.ContainsKey("Prerelease"));
        else Assert.Equal(suffix.Replace(".", "", StringComparison.Ordinal), data["Prerelease"]);
        Assert.False(data.ContainsKey("ExperimentalFeatures"));
        Assert.Equal("https://github.com/schroeder247/community-zabbix", data["ProjectUri"]);
        if (module == "Community.Zabbix")
        {
            Assert.False(manifest.ContainsKey("RequiredModules"));
            return;
        }
        // Pinned to the family's version: a sibling compiles against Community.Zabbix's internals, so it loads only beside
        // the copy it was built with (the build writes the pin; the template names the module). A prerelease names the
        // module only, because RequiredVersion is a System.Version and has no place for a prerelease label, and its
        // import checks the build instead (ZabbixModuleFamily; ProcessTests).
        object required = Assert.Single(((IEnumerable)manifest["RequiredModules"]!).Cast<object>());
        if (suffix.Length > 0)
        {
            Assert.Equal("Community.Zabbix", required);
            return;
        }
        Hashtable pin = Assert.IsType<Hashtable>(required);
        Assert.Equal("Community.Zabbix", pin["ModuleName"]);
        Assert.Equal(ReadManifest(ModuleUnderTest.Zabbix.Manifest)["GUID"], pin["GUID"]);
        Assert.Equal(manifest["ModuleVersion"], pin["RequiredVersion"]);
    }

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void The_build_writes_the_version_into_a_template_that_names_none(string module)
    {
        // The family's version is set in one place, Directory.Build.props. A template carries the placeholder and no
        // Prerelease (tools/Test-ZbxReleaseVersion.ps1 refuses another), and the build writes both for whatever version it
        // builds: a prerelease's label first in PSData, and none for a release.
        string template = File.ReadAllText(Path.Combine(ModuleUnderTest.Named(module).ProjectDirectory, module + ".psd1"));
        string folder = Path.Combine(Path.GetTempPath(), $"zbx-version-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            Hashtable Stamped(string text, string version, string prerelease)
            {
                string path = Path.Combine(folder, $"{Guid.NewGuid():N}.psd1");
                File.WriteAllText(path, HelpGen.ManifestVersion.Stamp(text, version, prerelease));
                return ReadManifest(path);
            }

            string placeholder = Path.Combine(folder, "template.psd1");
            File.WriteAllText(placeholder, template);
            Hashtable source = ReadManifest(placeholder);
            Assert.Equal(HelpGen.ManifestVersion.Placeholder, source["ModuleVersion"]);
            Assert.False(((Hashtable)((Hashtable)source["PrivateData"]!)["PSData"]!).ContainsKey("Prerelease"));

            Hashtable prerelease = Stamped(template, "2.3.4", "beta2");
            Assert.Equal("2.3.4", prerelease["ModuleVersion"]);
            Assert.Equal("beta2", ((Hashtable)((Hashtable)prerelease["PrivateData"]!)["PSData"]!)["Prerelease"]);

            // A release's, also from a manifest that carried a label: the label goes.
            Hashtable release = Stamped(HelpGen.ManifestVersion.Stamp(template, "2.3.4", "beta2"), "2.3.4", "");
            Assert.Equal("2.3.4", release["ModuleVersion"]);
            Hashtable data = (Hashtable)((Hashtable)release["PrivateData"]!)["PSData"]!;
            Assert.False(data.ContainsKey("Prerelease"));
            Assert.Equal("https://github.com/schroeder247/community-zabbix", data["ProjectUri"]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_manifest_without_a_place_for_the_version_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => HelpGen.ManifestVersion.Stamp("@{ RootModule = 'a.dll' }", "1.0.0", ""));
        Assert.Throws<InvalidDataException>(() => HelpGen.ManifestVersion.Stamp("@{\n    ModuleVersion = '0.0.0'\n}", "1.0.0", "rc1"));
    }

    [Fact]
    public void Every_module_assembly_carries_its_own_symbols()
    {
        // The module assemblies are in no NuGet package, so no .snupkg has their symbols, and a staged module folder holds
        // no .pdb (tools/Stage-ZbxModules.ps1): each embeds its portable PDB, which gives a stack trace its line numbers.
        // Read in the module folders as they are built, which staging copies.
        string[] assemblies =
        [
            .. ModuleUnderTest.All.Select(module => Path.Combine(module.BuildDirectory, module.AssemblyName + ".dll")),
            Path.Combine(ModuleUnderTest.Zabbix.BuildDirectory, "dependencies", "Community.Zabbix.PowerShell.Otlp.dll"),
        ];

        foreach (string assembly in assemblies)
        {
            using FileStream stream = File.OpenRead(assembly);
            using var reader = new System.Reflection.PortableExecutable.PEReader(stream);
            Assert.True(
                reader.ReadDebugDirectory().Any(entry => entry.Type == System.Reflection.PortableExecutable.DebugDirectoryEntryType.EmbeddedPortablePdb),
                $"{Path.GetFileName(assembly)} has no embedded PDB.");
            Assert.False(File.Exists(Path.ChangeExtension(assembly, ".pdb")), $"{Path.GetFileName(assembly)} has a .pdb beside it.");
        }
    }

    [Theory]
    [InlineData("Community.Zabbix.Agent")]
    [InlineData("Community.Zabbix.Proxy")]
    public void A_release_pins_a_sibling_to_Community_Zabbix_by_name_GUID_and_version(string module)
    {
        // about_Module_Manifests: a module specification is the module's name, optionally its GUID, and a version; the GUID
        // tells Community.Zabbix from another module of the name. The pin a release build writes, from the templates as
        // the build reads them (a prerelease build, which this run is, writes none).
        string template = Path.Combine(ModuleUnderTest.Named(module).ProjectDirectory, module + ".psd1");
        string zabbix = Path.Combine(ModuleUnderTest.Zabbix.ProjectDirectory, "Community.Zabbix.psd1");
        string pinned = Path.Combine(Path.GetTempPath(), $"zbx-pin-{Guid.NewGuid():N}", module + ".psd1");
        Directory.CreateDirectory(Path.GetDirectoryName(pinned)!);
        try
        {
            File.WriteAllText(pinned, HelpGen.ManifestRequiredModules.Pin(File.ReadAllText(template), "1.0.0", HelpGen.ManifestRequiredModules.Guids([zabbix])));

            Hashtable pin = Assert.IsType<Hashtable>(Assert.Single(((IEnumerable)ReadManifest(pinned)["RequiredModules"]!).Cast<object>()));
            Assert.Equal("Community.Zabbix", pin["ModuleName"]);
            Assert.Equal(ReadManifest(zabbix)["GUID"], pin["GUID"]);
            Assert.Equal("1.0.0", pin["RequiredVersion"]);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(pinned)!, recursive: true);
        }
    }

    [Fact]
    public void No_command_or_parameter_is_an_experimental_feature()
    {
        // ADR 0003: no command is hidden behind Enable-ExperimentalFeature.
        string[] experimental = [.. Cmdlets
            .Where(type => type.GetCustomAttributes<ExperimentalAttribute>().Any()
                || type.GetProperties().Any(property => property.GetCustomAttributes<ExperimentalAttribute>().Any()))
            .Select(type => type.Name)];

        Assert.Empty(experimental);
    }

    [Fact]
    public void The_module_Zabbix_carries_no_host_listener_or_database_assembly()
    {
        // The module must not carry EF Core, Npgsql, SQLite, Kestrel or the hosts to every user. It
        // speaks two protocols, the API (Community.Zabbix.Sdk) and the framed wire (Community.Zabbix.Wire, with BouncyCastle for PSK), and
        // carries nothing of the hosting packages or of the dependencies ADR 0006 removed (service discovery, YAML). The
        // health-check abstractions arrive with the SDK, whose client has its own check (ADR 0017, section 3).
        string[] forbidden = ["Community.Zabbix.Agent.dll", "Community.Zabbix.Proxy.dll", "Community.Zabbix.Agent.Storage.EntityFrameworkCore.dll", "Microsoft.EntityFrameworkCore", "Npgsql",
            "SQLitePCLRaw", "Microsoft.Data.Sqlite", "Microsoft.AspNetCore.",
            "Microsoft.Extensions.ServiceDiscovery", "YamlDotNet", "Zabbix.Configuration.Yaml"];
        string[] files = [.. Directory.EnumerateFiles(ModuleUnderTest.Zabbix.BuildDirectory, "*", SearchOption.AllDirectories).Select(Path.GetFileName)!];

        Assert.Contains("Community.Zabbix.Sdk.dll", files);
        Assert.Contains("Community.Zabbix.Wire.dll", files);
        Assert.Contains("BouncyCastle.Cryptography.dll", files);
        Assert.DoesNotContain(files, file => forbidden.Any(name => file.StartsWith(name, StringComparison.Ordinal)));
    }

    [Fact]
    public void A_secret_is_never_a_positional_string()
    {
        var parameters = Cmdlets
            .SelectMany(type => type.GetProperties().Select(property => (Type: type, Property: property, Attribute: property.GetCustomAttributes<ParameterAttribute>().ToArray())))
            .Where(parameter => parameter.Attribute.Length > 0)
            .ToArray();

        Assert.NotEmpty(parameters);
        foreach ((Type type, PropertyInfo property, ParameterAttribute[] attributes) in parameters)
        {
            bool secretType = property.PropertyType == typeof(SecureString) || property.PropertyType == typeof(PSCredential);
            // -AllowedPsk is a table of identity and key whose every key is a SecureString: [ZabbixAllowedPsk] takes
            // nothing else, so the secret is never text in it.
            bool secretName = SecretName().IsMatch(property.Name) && !(property.Name == "AllowedPsk" && property.GetCustomAttributes(typeof(ZabbixAllowedPskAttribute), false).Length == 1)
                // A builder's secret is the name of the user macro that holds it: [ZabbixSecretMacro] refuses any other text.
                && !property.IsDefined(typeof(ZabbixSecretMacroAttribute));
            Assert.False(secretName && !secretType, $"{type.Name}.{property.Name} carries a secret as {property.PropertyType.Name}; use SecureString or PSCredential");
            Assert.False(secretType && attributes.Any(attribute => attribute.Position != int.MinValue), $"{type.Name}.{property.Name} is a positional secret");
        }
        Assert.Contains(parameters, parameter => parameter.Property.PropertyType == typeof(SecureString));
    }

    [Fact]
    public void Every_ids_option_a_generated_Gets_get_parameters_carry_has_a_filter_parameter()
    {
        // A generated Get-Zbx<Entity>'s own *GetParameters record carries a *ids option (item.get's hostids, groupids,
        // ...) for every entity it can be filtered by, and every such option has a parameter of its own, not only
        // -Filter (the whole typed record): a ZabbixReference<TEntity>[] (resolved by name in one .get) when the option names one fixed
        // entity type, else a plain string[]? passthrough (ZabbixCmdletEmitter.ReferenceConceptObject explains each
        // case either way, in the emitter). The entity's own id option is exempt: its plural already equals the
        // wire field -Id itself binds.
        MethodInfo ofMethod = typeof(ZabbixEntities).GetMethod(nameof(ZabbixEntities.Of))!;
        Type[] generatedGetCommands = [.. Cmdlets.Where(type => ModuleUnderTest.IsGenerated(type)
            && type.BaseType is { IsGenericType: true } baseType && baseType.GetGenericTypeDefinition() == typeof(ZabbixGetCmdlet<,>))];
        Assert.NotEmpty(generatedGetCommands);

        foreach (Type command in generatedGetCommands)
        {
            Type[] typeArguments = command.BaseType!.GetGenericArguments();
            object shape = ofMethod.MakeGenericMethod(typeArguments[0]).Invoke(null, null)!;
            string idField = (string)shape.GetType().GetProperty("IdField")!.GetValue(shape)!;

            HashSet<string> reachable = [.. command.GetProperties()
                .Where(property => property.GetCustomAttributes<ParameterAttribute>().Any())
                .SelectMany(property => new[] { property.Name }.Concat(property.GetCustomAttribute<AliasAttribute>()?.AliasNames ?? []))];

            foreach (PropertyInfo idsProperty in typeArguments[1].GetProperties())
            {
                string? wire = idsProperty.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name;
                if (wire is null || idsProperty.PropertyType != typeof(string[]) || !wire.EndsWith("ids", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(wire, idField + "s", StringComparison.Ordinal)) continue;

                Assert.True(reachable.Contains(idsProperty.Name),
                    $"{command.Name}: {typeArguments[1].Name}.{idsProperty.Name} (wire '{wire}') has no filter parameter or alias reaching it");
            }
        }
    }

    [Fact]
    public void Every_cmdlet_derives_the_bridge_and_names_its_verb_by_constant()
    {
        string[] approved = [.. typeof(VerbsCommon).GetFields().Concat(typeof(VerbsCommunications).GetFields()).Concat(typeof(VerbsData).GetFields())
            .Concat(typeof(VerbsLifecycle).GetFields()).Concat(typeof(VerbsDiagnostic).GetFields()).Concat(typeof(VerbsSecurity).GetFields())
            .Concat(typeof(VerbsOther).GetFields()).Select(field => (string)field.GetValue(null)!)];

        Assert.All(Cmdlets, type => Assert.True(typeof(ZabbixCmdlet).IsAssignableFrom(type), $"{type.Name} does not derive ZabbixCmdlet"));
        Assert.All(Cmdlets, type => Assert.Contains(type.GetCustomAttribute<CmdletAttribute>()!.VerbName, approved));
        Assert.All(Cmdlets, type => Assert.StartsWith("Zbx", type.GetCustomAttribute<CmdletAttribute>()!.NounName, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_cmdlet_class_is_named_for_its_command_in_the_commands_namespace()
    {
        // An error id is "<id>,<the class's full name>", stable for the product's life: a class named for its command
        // (Get-ZbxHost is Community.Zabbix.PowerShell.Commands.GetZbxHostCommand, generated or hand-written) keeps its ids
        // when a command moves between the two.
        string[] offenders = [.. Cmdlets
            .Where(type => type.GetCustomAttribute<CmdletAttribute>() is { } cmdlet
                && type.FullName != "Community.Zabbix.PowerShell.Commands." + cmdlet.VerbName + cmdlet.NounName + "Command")
            .Select(type => type.FullName!)];

        Assert.Empty(offenders);
    }

    private static Hashtable ReadManifest(string path)
    {
        using var shell = System.Management.Automation.PowerShell.Create();
        shell.AddCommand("Import-PowerShellDataFile").AddParameter("Path", path);
        return (Hashtable)Shell.Invoke(shell, "Import-PowerShellDataFile " + path).Single().BaseObject;
    }

    private static IEnumerable<string> Strings(object? value) => value switch
    {
        string one => [one],
        IEnumerable many => many.Cast<object>().Select(item => item is PSObject wrapped ? (string)wrapped.BaseObject : (string)item),
        _ => [],
    };

    // A name that ends in what it holds, in either Zabbix spelling (passwd), a private key with its owner in front
    // (SPPrivateKey: the PEM content Zabbix calls sp_private_key), or an SNMP community (SnmpCommunity); TlsPskIdentity (a public label), TokenUrl (a URL) and an
    // SSH check's bare PrivateKey (the name of its key file, privatekey) are not secrets (ZabbixCmdletEmitter.SecretName
    // is the same rule over the wire names).
    [GeneratedRegex(@"(password|passwd|passphrase|secret|apikey|psk|token|.privatekey|community)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretName();

    [Fact]
    public void No_parameter_hides_a_member_of_PSCmdlet()
    {
        // A generated -Host declared `public new … Host` would hide PSCmdlet.Host (the PowerShell host); the
        // property takes its own name (LdapHost, HostReference) and -Host is its alias.
        string[] inherited = [.. typeof(PSCmdlet).GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Where(member => member.DeclaringType != typeof(object)).Select(member => member.Name)];
        string[] offenders = [.. CmdletTypes()
            .SelectMany(type => type.GetProperties().Where(property => property.GetCustomAttributes<ParameterAttribute>().Any() && inherited.Contains(property.Name))
                .Select(property => $"{type.Name}.{property.Name}"))];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_parameter_has_an_ordinary_setter()
    {
        // A parameter declared { get; init; } binds (PowerShell sets it by reflection) but says it cannot be
        // set after construction, which a cmdlet's parameters are; and a test or a proxy command cannot set it.
        string[] offenders = [.. CmdletTypes()
            .SelectMany(type => type.GetProperties().Where(property => property.GetCustomAttributes<ParameterAttribute>().Any())
                .Where(property => property.SetMethod?.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)) != false)
                .Select(property => $"{type.Name}.{property.Name}"))
            .Distinct()];

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_cmdlet_declares_a_void_OutputType()
    {
        // [OutputType(typeof(void))] told Get-Command a sink writes System.Void; a command
        // that writes nothing declares nothing (as PowerShell's own sinks do).
        string[] offenders = [.. CmdletTypes()
            .Where(t => t.GetCustomAttributes<OutputTypeAttribute>(true).SelectMany(o => o.Type).Any(n => n.Type == typeof(void)))
            .Select(t => t.Name)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_OutputType_names_what_is_written()
    {
        // OutputType is what Get-Command, tab completion and the help say a command writes: a bare PSObject or object
        // says nothing. A shaped answer names its ETS type (Zabbix.PowerShell.ServerInfo); only Invoke-ZbxApi, whose
        // answer is whatever the called method returns, writes untyped objects.
        string[] offenders = [.. ModuleUnderTest.AllCmdlets
            .Where(type => type.Name != "InvokeZbxApiCommand")
            .SelectMany(type => type.GetCustomAttributes<OutputTypeAttribute>(true).SelectMany(o => o.Type)
                .Where(name => name.Type == typeof(object) || name.Type == typeof(PSObject) || name.Type == typeof(PSCustomObject))
                .Select(name => $"{type.Name}: {name.Name}"))];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_exception_the_modules_export_is_a_designed_type()
    {
        // The libraries' rule (DesignConformanceTests.Exceptions_are_designed_types) over the three module assemblies:
        // derived from the type callers already catch, never Exception itself; an error.type of its own; sealed, with the
        // three standard constructors.
        Type[] general = [typeof(Exception), typeof(SystemException), typeof(ApplicationException)];
        string[] offenders = [.. ModuleUnderTest.All.SelectMany(module => module.Assembly.GetExportedTypes())
            .Where(type => typeof(Exception).IsAssignableFrom(type))
            .SelectMany(type => new[]
            {
                general.Contains(type.BaseType) ? $"{type.Name}: derives from {type.BaseType!.Name}" : null,
                type.GetInterfaces().Any(contract => contract.FullName == "Community.Zabbix.Diagnostics.IZabbixErrorTyped") ? null : $"{type.Name}: names no error.type",
                type.IsSealed ? null : $"{type.Name}: not sealed",
                type.GetConstructor(Type.EmptyTypes) is null || type.GetConstructor([typeof(string)]) is null || type.GetConstructor([typeof(string), typeof(Exception)]) is null
                    ? $"{type.Name}: lacks a standard constructor" : null,
            })
            .OfType<string>()];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_array_or_settable_collection_property_is_a_parameter()
    {
        // The modules suppress CA1819 (array properties) and CA2227 (settable collections) for one reason: the
        // parameter binder sets a multi-valued parameter, so it is an array or a hashtable with a setter. This keeps
        // the suppression honest: no other public property in the three assemblies is shaped so.
        string[] offenders = [.. ModuleUnderTest.All.SelectMany(module => module.Assembly.GetExportedTypes())
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(property => (Type: type, Property: property)))
            .Where(member => (member.Property.PropertyType.IsArray
                    || (member.Property.SetMethod is { IsPublic: true } setter && !setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit))
                        && typeof(System.Collections.IEnumerable).IsAssignableFrom(member.Property.PropertyType) && member.Property.PropertyType != typeof(string)))
                && !member.Property.GetCustomAttributes<ParameterAttribute>(true).Any()
                // An entity without names still overrides the base's abstract -Name (unbound: no [Parameter]).
                && member.Property.GetMethod?.GetBaseDefinition().IsAbstract != true)
            .Select(member => $"{member.Type.Name}.{member.Property.Name}")];

        Assert.Empty(offenders);
    }

    [Fact]
    public void High_impact_is_where_a_change_deletes_objects_or_data_and_the_link_and_tag_removals_and_Import_are_medium()
    {
        // docs/design/decisions.md, "PowerShell: confirmation is the engine's" (Learn, "Requesting Confirmation from
        // Cmdlets": Medium unless the change is highly disruptive). High, so it asks at the default $ConfirmPreference,
        // where a change deletes objects or data: every other Remove- (a generated delete, Remove-ZbxHttpTest),
        // Clear-ZbxHistory and Unpublish-ZbxAgentHost; nothing else is High. The link and tag removals are Medium, as the
        // Add- that undoes each is, and so is Import, which asks a second question when a rule deletes what the document
        // does not name. -Force or -Confirm:$false runs any of them unprompted.
        string[] medium = ["Remove-ZbxTag", "Remove-ZbxHostGroupMember", "Remove-ZbxHostTemplate", "Import-ZbxConfiguration"];
        string[] deletesData = ["Clear-ZbxHistory", "Unpublish-ZbxAgentHost"];
        string[] offenders = [.. CmdletTypes()
            .Select(t => t.GetCustomAttribute<CmdletAttribute>()!)
            .Select(c => (Name: $"{c.VerbName}-{c.NounName}", c.VerbName, c.ConfirmImpact))
            .Where(c => medium.Contains(c.Name, StringComparer.Ordinal)
                ? c.ConfirmImpact != ConfirmImpact.Medium
                : (c.VerbName == VerbsCommon.Remove || deletesData.Contains(c.Name, StringComparer.Ordinal)) != (c.ConfirmImpact == ConfirmImpact.High))
            .Select(c => $"{c.Name}: {c.ConfirmImpact}")];

        Assert.Empty(offenders);
        Assert.All(medium.Concat(deletesData), name => Assert.Contains(CmdletTypes(), t => t.GetCustomAttribute<CmdletAttribute>() is { } c && $"{c.VerbName}-{c.NounName}" == name));
    }

    [Fact]
    public void Every_OutputType_is_a_public_type()
    {
        // Get-Command's OutputType, Get-Member and a format view name the type a command writes: an internal one is a
        // type a script cannot name in a [OutputType] of its own, a cast or a -is test.
        string[] offenders = [.. CmdletTypes()
            .SelectMany(t => t.GetCustomAttributes<OutputTypeAttribute>(true).SelectMany(o => o.Type).Select(n => (Cmdlet: t, n.Type)))
            .Where(output => output.Type is { IsVisible: false })
            .Select(output => $"{output.Cmdlet.Name}: {output.Type!.FullName}")];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_cmdlet_with_PassThru_declares_what_it_passes_through()
    {
        string[] offenders = [.. CmdletTypes()
            .Where(t => t.GetProperty("PassThru") is not null && !t.GetCustomAttributes<OutputTypeAttribute>(true).Any())
            .Select(t => t.Name)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_high_impact_cmdlet_has_Force()
    {
        // Learn RD05: a command that prompts by default takes -Force so a script or a host that cannot prompt can run it.
        string[] offenders = [.. CmdletTypes()
            .Where(t => t.GetCustomAttribute<CmdletAttribute>()!.ConfirmImpact == ConfirmImpact.High && t.GetProperty("Force") is null)
            .Select(t => t.Name)];

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("Set")]
    [InlineData("Remove")]
    [InlineData("Clear")]
    [InlineData("Add")]
    [InlineData("Send")]
    [InlineData("Publish")]
    [InlineData("Import")]
    [InlineData("Copy")]
    [InlineData("Enable")]
    [InlineData("Disable")]
    [InlineData("Reset")]
    [InlineData("Unblock")]
    [InlineData("Sync")]
    [InlineData("Start")]
    [InlineData("Stop")]
    [InlineData("Unpublish")]
    [InlineData("Write")]
    [InlineData("Unregister")]
    public void Every_state_changing_verb_supports_ShouldProcess(string verb)
    {
        // Learn RD04. New- (builders that change nothing are in-memory, New-Object's precedent), Register- (a handler
        // registered in this runspace's own session) and Initialize-/Invoke- reads are decided per command.
        string[] offenders = [.. CmdletTypes()
            .Select(t => (Type: t, Cmdlet: t.GetCustomAttribute<CmdletAttribute>()!))
            .Where(c => c.Cmdlet.VerbName == verb && !c.Cmdlet.SupportsShouldProcess)
            .Select(c => c.Type.Name)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_command_on_the_target_base_says_which_objects_by_name_by_id_or_by_the_pipeline()
    {
        // Get-'s shape (docs/design/powershell-binding.md): -Name in ByName at position 0, -Id in ById with Get-'s type,
        // and the default set Pipeline, where a hidden -InputObject in every set takes objects, ids and names; an object no
        // name identifies has no ByName set, and its -Id is positional.
        Type[] targets = [.. CmdletTypes().Where(IsTarget)];
        var offenders = new List<string>();
        foreach (Type type in targets)
        {
            CmdletAttribute cmdlet = type.GetCustomAttribute<CmdletAttribute>()!;
            var info = new CmdletInfo($"{cmdlet.VerbName}-{cmdlet.NounName}", type);
            string name = info.Name;
            bool named = info.Parameters.ContainsKey("Name");
            string[] sets = [.. info.ParameterSets.Select(set => set.Name).Order(StringComparer.Ordinal)];
            string[] expected = named ? ["ById", "ByName", "Pipeline"] : ["ById", "Pipeline"];
            // A command with a scope (Set-ZbxUserMacro -Global) has the scope's two sets beside them: the switch's, in which
            // -Name and the scope's ids are optional (three sets that all need the switch are ambiguous to the binder
            // for a piped object), and the ids' own, without the switch.
            string? scope = CommandScope.SwitchOf(type);
            if (scope is not null)
            {
                expected = [.. expected.Append(scope).Append(scope + "ById").Order(StringComparer.Ordinal)];
                CommandParameterSetInfo switched = info.ParameterSets.Single(set => set.Name == scope);
                CommandParameterSetInfo byScopeId = info.ParameterSets.Single(set => set.Name == scope + "ById");
                CommandParameterInfo[] scopeIds = [.. byScopeId.Parameters.Where(p => p.IsMandatory)];
                if (scopeIds is not [{ ParameterType.IsArray: true } scopeId] || !typeof(IZabbixId).IsAssignableFrom(scopeId.ParameterType.GetElementType()) || byScopeId.Parameters.Any(p => p.Name == scope))
                    offenders.Add($"{name}/{byScopeId.Name}: not the scope's ids alone, mandatory and typed");
                else if (switched.Parameters.SingleOrDefault(p => p.Name == scopeId.Name) is not { IsMandatory: false })
                    offenders.Add($"{name}/{scope}: -{scopeId.Name} is not optional beside the switch");
                if (switched.Parameters.Single(p => p.Name == scope) is not { IsMandatory: true }) offenders.Add($"{name}/{scope}: the switch is not mandatory");
                if (named && switched.Parameters.SingleOrDefault(p => p.Name == "Name") is not { IsMandatory: false, Position: 0 }) offenders.Add($"{name}/{scope}: -Name is not optional at position 0");
            }
            if (!sets.SequenceEqual(expected)) offenders.Add($"{name}: sets {string.Join(",", sets)}");
            if (cmdlet.DefaultParameterSetName != ZabbixParameterSets.Pipeline) offenders.Add($"{name}: default set {cmdlet.DefaultParameterSetName}");
            foreach (CommandParameterSetInfo set in info.ParameterSets)
            {
                CommandParameterInfo? input = set.Parameters.SingleOrDefault(p => p.Name == "InputObject");
                if (input is not { ValueFromPipeline: true, IsMandatory: false } || input.ParameterType != typeof(PSObject[]))
                    offenders.Add($"{name}/{set.Name}: no hidden by-value -InputObject <PSObject[]>");
                if (set.Name == "ByName" && set.Parameters.Single(p => p.Name == "Name") is { IsMandatory: false } or { Position: not 0 })
                    offenders.Add($"{name}: -Name is not mandatory at position 0");
                if (set.Name == "ById" && set.Parameters.Single(p => p.Name == "Id") is var id && (!id.IsMandatory || id.ParameterType.GetElementType() is not { IsValueType: true } element || !typeof(IZabbixId).IsAssignableFrom(element) || id.Position != (named ? int.MinValue : 0)))
                    offenders.Add($"{name}: -Id is not a mandatory id array{(named ? string.Empty : " at position 0")}");
            }
            if (!info.Parameters["InputObject"].Attributes.OfType<ParameterAttribute>().All(use => use.DontShow)) offenders.Add($"{name}: -InputObject is shown");
        }

        Assert.True(targets.Length >= 84, $"{targets.Length} commands");
        Assert.Empty(offenders);
    }

    [Fact]
    public void No_parameter_set_takes_a_piped_object_by_value_twice()
    {
        // Learn, "Cmdlet Parameter Sets": one parameter per set takes the pipeline's object by value, or a piped object
        // binds to whichever the engine tries first.
        string[] offenders = [.. CmdletTypes()
            .Select(type => (Type: type, Cmdlet: type.GetCustomAttribute<CmdletAttribute>()!))
            .Select(c => new CmdletInfo($"{c.Cmdlet.VerbName}-{c.Cmdlet.NounName}", c.Type))
            .SelectMany(info => info.ParameterSets.Select(set => (info.Name, Set: set.Name, ByValue: set.Parameters.Where(p => p.ValueFromPipeline).Select(p => p.Name).ToArray())))
            .Where(set => set.ByValue.Length > 1)
            .Select(set => $"{set.Name}/{set.Set}: {string.Join(", ", set.ByValue)}")];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_name_a_command_selects_by_refuses_a_number_or_an_object()
    {
        // Remove-ZbxHost 10084 and Get-ZbxHost 10084 are ids written where a name goes: ZabbixNameAttribute refuses them at
        // binding (a quoted '10084' is still a name).
        Type[] selecting = [.. CmdletTypes().Where(type => IsTarget(type) || Derives(type, typeof(ZabbixGetCmdlet<,>)))];
        string[] offenders = [.. selecting
            .Select(type => (type, Name: type.GetProperty("Name")))
            .Where(c => c.Name?.GetCustomAttributes<ParameterAttribute>(true).Any(use => use.ParameterSetName == ZabbixParameterSets.ByName) == true
                && c.Name.GetCustomAttribute<ZabbixNameAttribute>() is null)
            .Select(c => c.type.Name)];

        Assert.True(selecting.Length > 100, $"{selecting.Length} commands");
        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_Session_and_every_session_command_s_Name_completes_the_running_sessions_of_its_kind()
    {
        // ADR 0023 §3: Tab after -Session or a session command's -Name offers the running sessions' names, not files; a
        // -Session also binds the session object or a running session's name, and takes the session's type. A watch is a
        // session too: Show-ZbxWatch names a running one.
        var sessionNoun = new Regex("^(Session(Log)?|ActiveProxy|Watch)$");
        List<string> offenders = [];
        int checkedCount = 0;
        foreach (Type type in CmdletTypes())
        {
            CmdletAttribute cmdlet = type.GetCustomAttribute<CmdletAttribute>()!;
            string noun = cmdlet.NounName["Zbx".Length..];
            foreach (PropertyInfo property in type.GetProperties().Where(p => p.GetCustomAttributes<ParameterAttribute>(true).Any()))
            {
                bool session = property.Name == "Session";
                bool name = property.Name == "Name" && sessionNoun.IsMatch(noun) && cmdlet.VerbName != VerbsLifecycle.Start;
                if (!session && !name) continue;
                checkedCount++;
                Type[] attributes = [.. property.GetCustomAttributes(true).Select(attribute => attribute.GetType()).Where(t => t.IsGenericType).Select(t => t.GetGenericTypeDefinition())];
                string command = $"{cmdlet.VerbName}-{cmdlet.NounName} -{property.Name}";
                if (!attributes.Contains(typeof(ZabbixSessionCompleterAttribute<>)) && !property.IsDefined(typeof(ZabbixAnySessionCompleterAttribute))) offenders.Add($"{command}: no session completer");
                if (session && (!attributes.Contains(typeof(ZabbixSessionAttribute<>)) || property.PropertyType.GetInterface("IZabbixSession") is null))
                    offenders.Add($"{command}: not a session bound by [ZabbixSession<T>]");
            }
        }

        Assert.True(checkedCount >= 17, $"{checkedCount} parameters");
        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_Session_takes_the_session_from_the_pipeline_by_value_and_never_by_property_name()
    {
        // ADR 0023 §3: Get- writes the session object, which every command with a -Session takes by value. Never by
        // property name: an active-proxy session's own Session property is the protocol's token, which would bind as a
        // session's name. Test-ZbxAgentItem is the reviewed exception: its pipeline carries the keys to test, and its
        // optional -Session picks the handlers they are answered by before the first key arrives.
        List<string> offenders = [];
        int checkedCount = 0;
        foreach (Type type in CmdletTypes())
        {
            if (type == typeof(Commands.TestZbxAgentItemCommand) || type.GetProperty("Session") is not { } property) continue;
            ParameterAttribute[] uses = [.. property.GetCustomAttributes<ParameterAttribute>(true)];
            if (uses.Length == 0) continue;
            checkedCount++;
            CmdletAttribute cmdlet = type.GetCustomAttribute<CmdletAttribute>()!;
            if (!uses.Any(use => use.ValueFromPipeline)) offenders.Add($"{cmdlet.VerbName}-{cmdlet.NounName}: not from the pipeline");
            if (uses.Any(use => use.ValueFromPipelineByPropertyName)) offenders.Add($"{cmdlet.VerbName}-{cmdlet.NounName}: by property name");
        }

        Assert.True(checkedCount >= 13, $"{checkedCount} commands");
        Assert.Empty(offenders);
    }

    private static bool IsTarget(Type type) => Derives(type, typeof(ZabbixTargetCmdlet<>));

    private static bool Derives(Type type, Type generic)
    {
        for (Type? t = type.BaseType; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == generic) return true;
        return false;
    }

    private static IEnumerable<Type> CmdletTypes() => ModuleUnderTest.AllCmdlets;
}
