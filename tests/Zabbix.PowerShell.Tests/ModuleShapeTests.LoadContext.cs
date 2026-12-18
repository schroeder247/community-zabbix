// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// What a module folder loads in the module's own load context: the <c>dependencies</c> folder beside the module assembly
/// (docs/adr/0028-module-load-context.md).
/// </summary>
public sealed partial class ModuleShapeTests
{
    /// <summary>The module's own assembly that the module calls across the boundary: the OTLP export.</summary>
    private const string Export = "Community.Zabbix.PowerShell.Otlp";

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void The_dependencies_folder_holds_the_OTLP_export_and_only_what_nothing_outside_it_references(string module)
    {
        // A reference is bound by the load context of the assembly that makes it: an assembly in the folder that one outside
        // it referenced would be bound in the default context too, and a script would meet two copies. The export itself is
        // the one name the module's assembly calls; its resolver answers that name from the folder.
        string folder = ModuleUnderTest.Named(module).BuildDirectory;
        Dictionary<string, string[]> inside = References(Path.Combine(folder, "dependencies"));
        Dictionary<string, string[]> outside = References(folder);

        Assert.Contains(Export, inside.Keys);
        Assert.Contains("OpenTelemetry", inside.Keys);
        Assert.Contains("OpenTelemetry.Exporter.OpenTelemetryProtocol", inside.Keys);
        Assert.Empty(inside.Keys.Intersect(outside.Keys, StringComparer.OrdinalIgnoreCase));
        Assert.Equal([], [.. outside
            .SelectMany(assembly => assembly.Value.Where(name => name != Export && inside.ContainsKey(name)).Select(name => $"{assembly.Key} references {name}"))]);
        Assert.Equal([], [.. inside.Keys.Where(name => name != Export && !inside.Values.Any(references => references.Contains(name, StringComparer.Ordinal)))]);
        Assert.Contains(outside, assembly => assembly.Value.Contains(Export, StringComparer.Ordinal));
    }

    /// <summary>Every assembly directly in <paramref name="folder"/> by its name, with the names of the assemblies it references.</summary>
    private static Dictionary<string, string[]> References(string folder)
    {
        var assemblies = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.dll") : [])
        {
            using var stream = File.OpenRead(file);
            using var image = new PEReader(stream);
            if (!image.HasMetadata) continue;
            MetadataReader metadata = image.GetMetadataReader();
            if (!metadata.IsAssembly) continue;
            assemblies[metadata.GetString(metadata.GetAssemblyDefinition().Name)] =
                [.. metadata.AssemblyReferences.Select(reference => metadata.GetString(metadata.GetAssemblyReference(reference).Name))];
        }
        return assemblies;
    }
}
