// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Reflection;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Refuses to import a module that requires Community.Zabbix beside a Community.Zabbix of another build
/// (docs/adr/0028-module-load-context.md, amendment). Community.Zabbix.Agent and Community.Zabbix.Proxy compile against
/// Community.Zabbix's internals, and their SDK assemblies against those of the SDK assemblies its folder holds, while
/// every assembly of the family is assembly version 1.0.0.0 (Directory.Build.props): the runtime binds a sibling to
/// whichever build is loaded, and a member that changed between the builds fails later, in the first command that reaches
/// it. A release's manifest pins the pair (RequiredVersion); a prerelease's can't, because a version in RequiredModules
/// becomes a package dependency on the release, which no prerelease satisfies. So the sibling checks at its import.
/// </summary>
/// <remarks>
/// Compiled into each sibling module from this one file (src/Zabbix.PowerShell.Module.targets), never into
/// Community.Zabbix: the check runs beside a Community.Zabbix of any build, the ones built before it included, so it uses
/// only the BCL and Community.Zabbix's public types, which every build of a major version keeps. The file version tells
/// the builds apart: every prerelease and the release of one version prefix has a fourth part of its own
/// (Directory.Build.props).
/// </remarks>
internal static class ZabbixModuleFamily
{
    /// <summary>
    /// Refuses the sibling module <paramref name="module"/> unless the Community.Zabbix loaded in the process is the build
    /// its assembly <paramref name="sibling"/> was built with.
    /// </summary>
    /// <param name="sibling">The sibling module's assembly.</param>
    /// <param name="module">The sibling module's name, as <c>Get-Module</c> shows it.</param>
    /// <exception cref="FileLoadException">The loaded Community.Zabbix is another build.</exception>
    internal static void Verify(Assembly sibling, string module)
    {
        Assembly zabbix = typeof(ZabbixCmdlet).Assembly;
        string? built = sibling.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        string? loaded = zabbix.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        if (string.Equals(built, loaded, StringComparison.Ordinal)) return;
        string release = Release(sibling);
        throw new FileLoadException(string.Format(CultureInfo.InvariantCulture,
            "{0} {1} needs the Community.Zabbix it was built with (file version {2}), but this session loaded Community.Zabbix file version {3} from {4}. Install Community.Zabbix at the same version (Install-PSResource -Name Community.Zabbix -Version {1}{5}), or both modules at one version, then start a new session.",
            module, release, built, loaded, Path.GetDirectoryName(zabbix.Location), release.Contains('-', StringComparison.Ordinal) ? " -Prerelease" : string.Empty), zabbix.Location);
    }

    // The version as the PowerShell Gallery shows it: the informational version 1.0.0-alpha.1+<commit> is 1.0.0-alpha1,
    // since a module's prerelease label is letters and digits only (tools/Test-ZbxReleaseVersion.ps1).
    private static string Release(Assembly assembly)
    {
        string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? assembly.GetName().Version?.ToString(3) ?? string.Empty;
        int label = version.IndexOf('-', StringComparison.Ordinal);
        return label < 0 ? version : version[..label] + "-" + version[(label + 1)..].Replace(".", string.Empty, StringComparison.Ordinal);
    }
}
