// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.HelpGen;

/// <summary>
/// The version a built manifest carries (<see cref="ZabbixWriteManifestExportsTask.ModuleVersion"/> and
/// <see cref="ZabbixWriteManifestExportsTask.Prerelease"/>): the build writes it from Directory.Build.props, the one place
/// the family's version is set, so a module's manifest always names the version of the assemblies beside it. The
/// template's own <c>ModuleVersion</c> is the placeholder <see cref="Placeholder"/> and it carries no <c>Prerelease</c>.
/// </summary>
internal static partial class ManifestVersion
{
    /// <summary>The <c>ModuleVersion</c> a manifest template carries: a manifest must name one, and the build replaces it.</summary>
    internal const string Placeholder = "0.0.0";

    /// <summary>
    /// <paramref name="manifest"/> with <c>ModuleVersion</c> set to <paramref name="version"/> and
    /// <c>PrivateData.PSData.Prerelease</c> to <paramref name="prerelease"/>, the first key of <c>PSData</c>; with an
    /// empty label the manifest carries no <c>Prerelease</c>, as a release's must not.
    /// </summary>
    /// <param name="manifest">The manifest's text, PowerShell data.</param>
    /// <param name="version">The module's version, three numeric parts (<c>1.0.0</c>).</param>
    /// <param name="prerelease">The prerelease label, letters and digits (<c>rc1</c>), or empty for a release.</param>
    /// <returns>The manifest's text at that version.</returns>
    /// <exception cref="InvalidDataException">The manifest has no <c>ModuleVersion</c>, or a label and no <c>PSData</c> to carry it.</exception>
    internal static string Stamp(string manifest, string version, string prerelease)
    {
        if (!ModuleVersion().IsMatch(manifest)) throw new InvalidDataException("The manifest has no ModuleVersion = '…' line to write the version to.");
        manifest = ModuleVersion().Replace(manifest, match => match.Groups[1].Value + "'" + version + "'", 1);
        manifest = PrereleaseLine().Replace(manifest, string.Empty);
        if (prerelease.Length == 0) return manifest;
        if (!PsData().IsMatch(manifest)) throw new InvalidDataException("The manifest has no PrivateData.PSData block to carry the Prerelease label.");
        return PsData().Replace(manifest, match => match.Value + match.Groups[1].Value + "    Prerelease   = '" + prerelease + "'" + match.Groups[2].Value, 1);
    }

    [GeneratedRegex(@"^(\s*ModuleVersion\s*=\s*)'[^']*'", RegexOptions.Multiline)]
    private static partial Regex ModuleVersion();

    [GeneratedRegex(@"^[ \t]*Prerelease\s*=\s*'[^']*'[ \t]*\r?\n", RegexOptions.Multiline)]
    private static partial Regex PrereleaseLine();

    // The block's opening line, with its indentation (1) and its line ending (2): the label goes on the next line, one level in.
    [GeneratedRegex(@"^([ \t]*)PSData\s*=\s*@\{[ \t]*(\r?\n)", RegexOptions.Multiline)]
    private static partial Regex PsData();
}
