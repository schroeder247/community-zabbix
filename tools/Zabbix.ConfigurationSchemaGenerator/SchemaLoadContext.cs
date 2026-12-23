// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace Community.Zabbix.ConfigurationSchemaGenerator;

/// <summary>
/// Loads the compiled package and its references from the paths the build resolved, read into memory so no file stays open
/// against the next build. The runtime's own assemblies come from the runtime, and a reference into a targeting pack (a
/// reference assembly, which can't run) from the shared framework beside it.
/// </summary>
internal sealed class SchemaLoadContext : AssemblyLoadContext
{
    private static readonly string s_runtime = RuntimeEnvironment.GetRuntimeDirectory();

    private readonly Dictionary<string, string> _references = new(StringComparer.OrdinalIgnoreCase);

    public SchemaLoadContext(IEnumerable<string> references)
        : base("ConfigurationSchema", isCollectible: true)
    {
        foreach (string reference in references)
            _references.TryAdd(Path.GetFileNameWithoutExtension(reference), reference);
    }

    public string? PathOf(string name) => _references.GetValueOrDefault(name);

    public Assembly LoadFile(string path)
    {
        using var image = new MemoryStream(File.ReadAllBytes(path));
        return LoadFromStream(image);
    }

    public Assembly? TryLoad(AssemblyName name)
    {
        try
        {
            return LoadFromAssemblyName(name);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not { } name || File.Exists(Path.Combine(s_runtime, name + ".dll")) || !_references.TryGetValue(name, out string? path))
            return null;
        return LoadFile(Implementation(path));
    }

    // packs/Microsoft.AspNetCore.App.Ref/<version>/ref/<tfm>/<file> runs as shared/Microsoft.AspNetCore.App/<version>/<file>.
    private static string Implementation(string path)
    {
        string[] parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        int packs = Array.LastIndexOf(parts, "packs");
        if (packs < 0 || packs + 2 >= parts.Length || !parts[packs + 1].EndsWith(".Ref", StringComparison.Ordinal))
            return path;
        string shared = Path.GetDirectoryName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(s_runtime)))!;
        string implementation = Path.Combine(shared, parts[packs + 1][..^".Ref".Length], parts[packs + 2], Path.GetFileName(path));
        return File.Exists(implementation) ? implementation : path;
    }
}
