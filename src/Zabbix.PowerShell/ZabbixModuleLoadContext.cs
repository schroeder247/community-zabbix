// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Reflection;
using System.Runtime.Loader;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The module's own load context (docs/adr/0028-module-load-context.md): it holds the assemblies of the module folder's
/// <c>dependencies</c> folder, the OTLP export and what only the export references (the OpenTelemetry SDK), and binds every
/// reference they make to one of them in the folder, whatever another module loaded into the default context. Learn's
/// pattern for a module's dependencies ("Resolving PowerShell module assembly dependency conflicts"): an assembly is loaded
/// in a context of the module's own, the first context an assembly is loaded into resolves its references, and the
/// folder keeps the default context's own resolution from finding them.
/// </summary>
/// <remarks>
/// <para>What the folder's assemblies share with the rest of the module, the Microsoft.Extensions types the export takes and
/// returns among them, is the default context's: a reference to an assembly of the module's closure outside the folder is
/// answered there (<see cref="AssemblyLoadContext.Default"/>, where the module's own resolver loads it from the module
/// folder on its first request), and a reference to the runtime's own assemblies falls back to it, so a type crosses the
/// boundary as one type.</para>
/// <para>PowerShell resolves a script's type names in the default context only (its <c>ClrFacade</c>), so nothing a script
/// names or a command's parameter takes may come from here; the folder's content is held to that by
/// <c>ModuleShapeTests</c>. The context is never unloaded: the module assembly that holds it stays loaded for the life of
/// the process, and a module imported again finds the same context.</para>
/// </remarks>
internal sealed class ZabbixModuleLoadContext : AssemblyLoadContext
{
    private readonly FrozenDictionary<string, string> _files;
    private readonly AssemblyDependencyResolver _closure;

    /// <summary>Reads the assemblies of <paramref name="folder"/>; a file that is not an assembly is left out.</summary>
    /// <param name="folder">The module folder's <c>dependencies</c> folder.</param>
    /// <param name="closure">The module's dependency closure, whose other assemblies the default context holds.</param>
    internal ZabbixModuleLoadContext(string folder, AssemblyDependencyResolver closure)
        : base(ModuleName, isCollectible: false)
    {
        _closure = closure;
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(folder))
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*.dll"))
            {
                try
                {
                    files[AssemblyName.GetAssemblyName(file).Name!] = file;
                }
                catch (BadImageFormatException)
                {
                }
            }
        }
        _files = files.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The context's name, the module's: a script that lists the process's load contexts finds it by this.</summary>
    internal const string ModuleName = "Community.Zabbix";

    /// <summary>Whether the folder holds <paramref name="name"/> at a version at least the requested one.</summary>
    /// <param name="name">A reference.</param>
    internal bool Holds(AssemblyName name)
        => name.Name is { } simple && _files.TryGetValue(simple, out string? path) && AssemblyName.GetAssemblyName(path).Version >= name.Version;

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (Holds(assemblyName)) return LoadFromAssemblyPath(_files[assemblyName.Name!]);
        // Shared with the rest of the module: the default context's copy, loaded from the module folder on its first request.
        return _closure.ResolveAssemblyToPath(assemblyName) is not null ? Default.LoadFromAssemblyName(assemblyName) : null;
    }
}
