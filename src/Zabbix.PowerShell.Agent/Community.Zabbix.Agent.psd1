# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# The module manifest of Community.Zabbix.Agent (docs/adr/0003-powershell-module-split.md). It requires the module Community.Zabbix, whose
# connection, context and sessions its commands use; Import-Module Community.Zabbix.Agent imports Community.Zabbix first.
#
# In the source tree this manifest is a template whose CmdletsToExport / AliasesToExport are empty; the ZabbixGenerateManifest target
# (src/Zabbix.PowerShell.Module.targets) fills both arrays in the build's own copy (obj/<config>/<tfm>/module/, copied
# into the module folder) from the [Cmdlet]/[Alias] attributes in Commands/*.cs; never a wildcard, so command discovery
# does not load the assembly. Nothing generated is checked in (docs/adr/0004-conventions.md).
# The template's ModuleVersion is the placeholder 0.0.0 and it names no Prerelease: the same target writes the version
# into the build's copy, from VersionPrefix and VersionSuffix in Directory.Build.props, the one place it is set.
@{
    RootModule           = 'Community.Zabbix.PowerShell.Agent.dll'
    ModuleVersion        = '0.0.0'
    GUID                 = '8f3c1e52-4d7a-4b19-9a6e-2c5d8b0f7a13'
    Author               = 'Community Zabbix contributors'
    CompanyName          = 'Community Zabbix contributors'
    Copyright            = 'Copyright (c) 2026 Community Zabbix contributors'
    Description          = 'Zabbix agents from PowerShell: active and passive agent sessions with scriptblock item handlers, and agent-host provisioning, over the Community Zabbix SDK. Provided "as is", without warranty of any kind: use at your own risk. This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.'
    # net10.0: pwsh 7.6 is the first PowerShell on .NET 10.
    PowerShellVersion    = '7.6'
    CompatiblePSEditions = @('Core')
    # By name here; a release build pins it to the family's version and Community.Zabbix's GUID (RequiredVersion,
    # src/Zabbix.PowerShell.Module.targets), because this module compiles against Community.Zabbix's internals. A
    # prerelease can't pin it, so the import refuses a Community.Zabbix of another build (ZabbixModuleFamily).
    # tools/Test-ZbxModuleInstall.ps1 proves the three install together from a feed.
    RequiredModules      = @('Community.Zabbix')
    CmdletsToExport      = @()
    AliasesToExport      = @()
    FunctionsToExport    = @()
    VariablesToExport    = @()
    # The views of this module's own output types (hand-written).
    FormatsToProcess     = @('Community.Zabbix.Agent.format.ps1xml')
    PrivateData          = @{
        PSData = @{
            Tags         = @('Zabbix', 'Monitoring', 'Observability', 'Agent', 'PSEdition_Core', 'Linux', 'Windows', 'MacOS')
            LicenseUri   = 'https://github.com/schroeder247/community-zabbix/blob/main/LICENSE'
            ProjectUri   = 'https://github.com/schroeder247/community-zabbix'
            IconUri      = 'https://raw.githubusercontent.com/schroeder247/community-zabbix/main/assets/icon.png'
            ReleaseNotes = 'https://github.com/schroeder247/community-zabbix/blob/main/CHANGELOG.md'
        }
    }
}
