// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.Loader;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The process-wide resolver the module Community.Zabbix lends its folder through: it sees every unresolved reference of every
/// module in the session, so it answers only for an assembly of its own closure, at a version at least the requested
/// one; and it opens the module's own load context to the module's OTLP export, which binds what it references there.
/// Each test runs it over a copy of the module folder with a stray assembly added, and loads into a collectible context
/// of its own, so nothing reaches the test process's default context.
/// </summary>
public sealed class ZabbixModuleDependenciesTests : IDisposable
{
    private const string Shared = "Polly.Core";

    private const string Export = "Community.Zabbix.PowerShell.Otlp";

    /// <summary>A shared assembly of the closure that another module may carry at a lower assembly version.</summary>
    private const string Logging = "Microsoft.Extensions.Logging.Abstractions";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"zbx-deps-{Guid.NewGuid():N}");
    private readonly AssemblyLoadContext _context = new("zbx-deps", isCollectible: true);
    private readonly ZabbixModuleDependencies _resolver;
    private readonly Version _shipped;

    public ZabbixModuleDependenciesTests()
    {
        // The module assembly, its .deps.json (the closure), one shared assembly of the closure, and an assembly the
        // closure does not name, dropped beside them (a sibling's assembly).
        Directory.CreateDirectory(_folder);
        string module = ModuleUnderTest.Zabbix.BuildDirectory;
        string assembly = ModuleUnderTest.Zabbix.AssemblyName;
        foreach (string file in new[] { assembly + ".dll", assembly + ".deps.json", Shared + ".dll", Logging + ".dll" })
            File.Copy(Path.Combine(module, file), Path.Combine(_folder, file));
        File.Copy(ModuleUnderTest.Agent.Assembly.Location, Path.Combine(_folder, ModuleUnderTest.Agent.AssemblyName + ".dll"));
        // The module's own load context's folder: the export and the OpenTelemetry SDK it alone references.
        Directory.CreateDirectory(Path.Combine(_folder, ZabbixModuleDependencies.Folder));
        foreach (string file in new[] { Export + ".dll", "OpenTelemetry.dll", "OpenTelemetry.Api.dll" })
            File.Copy(Path.Combine(module, ZabbixModuleDependencies.Folder, file), Path.Combine(_folder, ZabbixModuleDependencies.Folder, file));
        _resolver = new ZabbixModuleDependencies(Path.Combine(_folder, assembly + ".dll"));
        _shipped = AssemblyName.GetAssemblyName(Path.Combine(_folder, Shared + ".dll")).Version!;
    }

    public static TheoryData<string> AtMostShipped => ["", ", Version=0.0.0.0", ", Version=shipped"];

    [Theory]
    [MemberData(nameof(AtMostShipped))]
    public void A_shared_assembly_requested_at_or_below_the_shipped_version_is_served_from_the_module_folder(string version)
    {
        var requested = new AssemblyName(Shared + version.Replace("shipped", _shipped.ToString(), StringComparison.Ordinal));

        Assembly? served = _resolver.Resolve(_context, requested);

        // By the folder's own unique name: the temporary path is spelled differently once loaded (macOS's /var is a
        // link to /private/var, Windows may shorten a folder to its 8.3 name).
        Assert.EndsWith(Path.Combine(Path.GetFileName(_folder), Shared + ".dll"), served?.Location, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shared_assembly_requested_at_a_higher_version_than_the_shipped_one_is_not_served()
    {
        var requested = new AssemblyName($"{Shared}, Version={_shipped.Major + 1}.0.0.0");

        Assert.Null(_resolver.Resolve(_context, requested));
    }

    [Fact]
    public void An_assembly_in_the_folder_that_the_module_closure_does_not_name_is_not_served()
    {
        Assert.Null(_resolver.Resolve(_context, new AssemblyName(ModuleUnderTest.Agent.AssemblyName)));
    }

    [Fact]
    public void A_name_the_folder_does_not_hold_is_not_served()
    {
        Assert.Null(_resolver.Resolve(_context, new AssemblyName("Contoso.Unrelated")));
    }

    [Fact]
    public void The_modules_own_assembly_in_the_dependencies_folder_is_served_from_the_modules_own_load_context()
    {
        Assembly? served = _resolver.Resolve(_context, new AssemblyName(Export));

        Assert.NotNull(served);
        Assert.Same(_resolver.Context, AssemblyLoadContext.GetLoadContext(served));
        Assert.EndsWith(Path.Combine(ZabbixModuleDependencies.Folder, Export + ".dll"), served.Location, StringComparison.Ordinal);
    }

    [Fact]
    public void A_third_party_assembly_in_the_dependencies_folder_is_not_served_to_another_context()
    {
        // Another module's reference to the OpenTelemetry SDK gets no answer, so that module loads its own copy.
        Assert.Null(_resolver.Resolve(_context, new AssemblyName("OpenTelemetry")));
    }

    [Fact]
    public void A_closure_assembly_loaded_at_a_lower_assembly_version_refuses_the_import_naming_both()
    {
        // A context holds one copy of a name and binds a reference only to a copy of at least its version, so the module
        // could neither use the older copy nor load its own beside it: refused at the import, in the module's words, not at
        // the first command that reaches the assembly, in the runtime's.
        string older = typeof(ZabbixModuleDependenciesTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "OlderLoggingAbstractions").Value!;
        Version shipped = AssemblyName.GetAssemblyName(Path.Combine(_folder, Logging + ".dll")).Version!;
        Version held = _context.LoadFromAssemblyPath(Path.GetFullPath(older)).GetName().Version!;

        FileLoadException refused = Assert.Throws<FileLoadException>(() => _resolver.Verify(_context));

        Assert.True(held < shipped, $"{held} is not lower than {shipped}");
        Assert.StartsWith($"The module needs {Logging} {shipped} or newer, but the session already loaded {Logging} {held}", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Start a new session and import Community.Zabbix", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_modules_own_load_context_binds_what_the_folder_holds_there_and_shares_the_rest_with_the_default_context()
    {
        Assembly held = _resolver.Context.LoadFromAssemblyName(new AssemblyName("OpenTelemetry.Api"));
        Assembly shared = _resolver.Context.LoadFromAssemblyName(new AssemblyName(Shared));

        Assert.Same(_resolver.Context, AssemblyLoadContext.GetLoadContext(held));
        Assert.EndsWith(Path.Combine(ZabbixModuleDependencies.Folder, "OpenTelemetry.Api.dll"), held.Location, StringComparison.Ordinal);
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(shared));
    }

    public void Dispose()
    {
        _context.Unload();
        // The unloaded context's files may still be mapped until it is collected; the folder is a temp folder.
        try { Directory.Delete(_folder, recursive: true); }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }
}
