# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Builds the three modules as a release builds them (no VersionSuffix), and publishes and installs them from a local
    repository, while the repository's own version is still a prerelease.

.DESCRIPTION
    A release's manifests differ from a prerelease's: they carry no Prerelease label, and a sibling's RequiredModules is
    pinned to Community.Zabbix by name, GUID and exact version (src/Zabbix.PowerShell.Module.targets). Every build before
    the release commit has a VersionSuffix, so without this check the pinned form would meet Publish-PSResource,
    Install-PSResource and Import-Module for the first time on the PowerShell Gallery, where a version can be published
    once.

    The tree is copied to a temporary folder (the files git tracks and the untracked ones it does not ignore), so the
    release-shaped build leaves the caller's bin/ and obj/ as they were. There the two sibling module projects, and
    Community.Zabbix through them, are built with -p:VersionSuffix= and staged (tools/Stage-ZbxModules.ps1). The staged
    manifests must be a release's: ModuleVersion is VersionPrefix, no Prerelease, and each sibling requires
    Community.Zabbix by ModuleName, its GUID and RequiredVersion. Then tools/Test-ZbxModuleInstall.ps1 publishes them to a
    local repository and installs them without -Prerelease.

    CI runs this on Linux and macOS. It needs git and tools/Test-ZbxModuleInstall.ps1.

.EXAMPLE
    pwsh -NoProfile -File tools/Test-ZbxReleaseModules.ps1
#>
[CmdletBinding()]
param(
    # The build configuration.
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$temporary = [IO.Path]::GetTempPath()
if ($IsMacOS) {
    # The SDK resolves source paths through /var -> /private/var. Use the same root for the project and its .editorconfig.
    $temporary = & /bin/realpath $temporary
    if ($LASTEXITCODE -ne 0 -or -not $temporary) { throw 'Cannot resolve the temporary directory for the release build.' }
}
$work = Join-Path $temporary "zbx-release-modules-$([guid]::NewGuid().ToString('N'))"
try {
    $files = @(& git -C $root ls-files --cached --others --exclude-standard)
    if ($LASTEXITCODE -ne 0 -or -not $files) { throw "Test-ZbxReleaseModules: git could not list the tree's files (exit code $LASTEXITCODE)." }
    foreach ($file in $files) {
        $source = Join-Path $root $file
        # A file deleted in the working tree is still listed.
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { continue }
        $destination = Join-Path $work $file
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $source -Destination $destination
    }

    $evaluated = & dotnet msbuild (Join-Path $work 'src/Zabbix.Sdk/Zabbix.Sdk.csproj') -getProperty:VersionPrefix
    if ($LASTEXITCODE -ne 0) { throw "Test-ZbxReleaseModules: MSBuild could not evaluate the version: $evaluated" }
    $prefix = ([string]$evaluated).Trim()

    foreach ($project in 'Zabbix.PowerShell.Agent', 'Zabbix.PowerShell.Proxy') {
        & dotnet build (Join-Path $work "src/$project/$project.csproj") --configuration $Configuration -warnaserror '-p:VersionSuffix=' | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Test-ZbxReleaseModules: $project did not build as a release (-p:VersionSuffix=; exit code $LASTEXITCODE)." }
    }
    $stage = Join-Path $work 'stage'
    & (Join-Path $work 'tools/Stage-ZbxModules.ps1') -Configuration $Configuration -Destination $stage | Out-Host

    $failures = [Collections.Generic.List[string]]::new()
    $guid = (Import-PowerShellDataFile -Path (Join-Path $stage 'Community.Zabbix/Community.Zabbix.psd1')).GUID
    foreach ($module in 'Community.Zabbix', 'Community.Zabbix.Agent', 'Community.Zabbix.Proxy') {
        $data = Import-PowerShellDataFile -Path (Join-Path $stage "$module/$module.psd1")
        if ($data.ModuleVersion -ne $prefix) { $failures.Add("$module has ModuleVersion '$($data.ModuleVersion)'; a release's is VersionPrefix, '$prefix'.") }
        if ($data.PrivateData.PSData.ContainsKey('Prerelease')) { $failures.Add("$module carries Prerelease '$($data.PrivateData.PSData['Prerelease'])'; a release carries none.") }
        if ($module -eq 'Community.Zabbix') { continue }
        $required = @($data.RequiredModules)
        $pin = if ($required.Count -eq 1 -and $required[0] -is [hashtable]) { $required[0] } else { $null }
        if (-not $pin -or $pin['ModuleName'] -ne 'Community.Zabbix' -or $pin['GUID'] -ne $guid -or $pin['RequiredVersion'] -ne $prefix) {
            $failures.Add("$module does not require Community.Zabbix by ModuleName, GUID '$guid' and RequiredVersion '$prefix' (a release's pin).")
        }
    }
    if ($failures.Count) { throw "Test-ZbxReleaseModules: $($failures -join ' ')" }

    & (Join-Path $work 'tools/Test-ZbxModuleInstall.ps1') -Stage $stage
}
finally {
    Remove-Item -Path $work -Recurse -Force -ErrorAction SilentlyContinue
}
