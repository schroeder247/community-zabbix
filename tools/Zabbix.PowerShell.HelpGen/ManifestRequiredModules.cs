// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.HelpGen;

/// <summary>
/// A release's pin of the modules a manifest requires (<see cref="ZabbixWriteManifestExportsTask.RequiredVersion"/>): each
/// name in <c>RequiredModules</c> becomes the module specification about_Module_Manifests describes, the module's name,
/// its <c>GUID</c> and the exact version, so a sibling loads only beside the Community.Zabbix it was built with, and never
/// beside another module that happens to have the name.
/// </summary>
internal static partial class ManifestRequiredModules
{
    /// <summary>The <c>GUID</c> each manifest declares, by the module name its file is named for.</summary>
    /// <param name="manifests">The manifests' paths (<c>&lt;module&gt;.psd1</c>).</param>
    /// <returns>Each module's GUID; a manifest that declares none is left out.</returns>
    internal static IReadOnlyDictionary<string, string> Guids(IEnumerable<string> manifests)
        => manifests.Select(path => (Module: Path.GetFileNameWithoutExtension(path), Guid: Guid().Match(File.ReadAllText(path))))
            .Where(manifest => manifest.Guid.Success)
            .ToDictionary(manifest => manifest.Module, manifest => manifest.Guid.Groups[1].Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="manifest"/> with every name in its <c>RequiredModules</c> pinned to <paramref name="version"/>:
    /// <c>@{ ModuleName = '…'; GUID = '…'; RequiredVersion = '…' }</c>, without the <c>GUID</c> for a module
    /// <paramref name="guids"/> does not know.
    /// </summary>
    /// <param name="manifest">The manifest's text, PowerShell data.</param>
    /// <param name="version">The release version.</param>
    /// <param name="guids">The required modules' GUIDs, by name.</param>
    /// <returns>The pinned manifest's text.</returns>
    internal static string Pin(string manifest, string version, IReadOnlyDictionary<string, string> guids)
        => Required().Replace(manifest, match => match.Groups[1].Value + "@(" + string.Join(", ", Name().Matches(match.Groups[2].Value)
            .Select(name => name.Groups[1].Value)
            .Select(name => "@{ ModuleName = '" + name + "'" + (guids.TryGetValue(name, out string? guid) ? "; GUID = '" + guid + "'" : string.Empty) + "; RequiredVersion = '" + version + "' }")) + ")");

    [GeneratedRegex(@"^\s*GUID\s*=\s*'([^']+)'", RegexOptions.Multiline)]
    private static partial Regex Guid();

    [GeneratedRegex(@"(RequiredModules\s*=\s*)@\(([^)]*)\)")]
    private static partial Regex Required();

    [GeneratedRegex(@"'([^']+)'")]
    private static partial Regex Name();
}
