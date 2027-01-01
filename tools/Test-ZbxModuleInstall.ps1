# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Publishes the three staged modules to a temporary local PSResource repository and installs Community.Zabbix.Agent and
    Community.Zabbix.Proxy from it, the way a user installs them from the PowerShell Gallery: with -Prerelease when the
    staged manifests carry a prerelease label, and without it for a release.

.DESCRIPTION
    The gate for the modules' dependency graph (docs/adr/0003-powershell-module-split.md): Community.Zabbix.Agent and
    Community.Zabbix.Proxy require Community.Zabbix, and Publish-PSResource turns RequiredModules into the package's dependency. A version
    range there that the published Community.Zabbix does not satisfy makes Install-PSResource Community.Zabbix.Agent fail
    although every module is on the feed; this script finds that before a release does.

    The steps are the release workflow's, by the script it publishes with (tools/Publish-ZbxModules.ps1): Community.Zabbix
    first, then the siblings. The publish then runs a second time and must publish nothing, as a release run again after
    a failure must not stop at a module the Gallery already holds. Then Community.Zabbix.Agent and Community.Zabbix.Proxy
    are installed, which must pull Community.Zabbix in as their dependency, each at the staged manifest's version, and
    each is imported by name from the installed location.

    A release's manifests (no prerelease label) pin a sibling's RequiredModules to Community.Zabbix by name, GUID and
    exact version, where a prerelease's name it only (src/Zabbix.PowerShell.Module.targets). The form staged is the form
    checked; tools/Test-ZbxReleaseModules.ps1 stages a release's while the repository's version is a prerelease.

    Everything runs in a child pwsh whose HOME (and the XDG directories under it) is a temporary folder, so the repository
    registration and the installed modules never touch the caller's own PowerShell configuration; the folder is
    deleted at the end. It runs on Linux and macOS (the CI runner), where those variables are the user scope. On macOS
    PSResourceGet keeps its repository list under ~/Library/Application Support whatever HOME says, so the repository
    is registered under a name of its own and unregistered when the check ends, pass or fail.

.EXAMPLE
    pwsh -NoProfile -File tools/Stage-ZbxModules.ps1 -Destination stage
    pwsh -NoProfile -File tools/Test-ZbxModuleInstall.ps1 -Stage stage
#>
[CmdletBinding()]
param(
    # The folder tools/Stage-ZbxModules.ps1 staged the three module folders in.
    [Parameter(Mandatory)]
    [string]$Stage
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($IsWindows) { throw 'Test-ZbxModuleInstall: the sandboxed user scope is built from HOME and XDG_*; run it on Linux or macOS.' }

$Stage = (Resolve-Path $Stage).Path
foreach ($name in 'Community.Zabbix', 'Community.Zabbix.Agent', 'Community.Zabbix.Proxy') {
    if (-not (Test-Path (Join-Path $Stage "$name/$name.psd1"))) { throw "Test-ZbxModuleInstall: no $name/$name.psd1 under '$Stage'; run tools/Stage-ZbxModules.ps1 first." }
}

# The version the stage carries, as its manifests state it: all three agree, and it is the version that must install.
$versions = @(@(foreach ($name in 'Community.Zabbix', 'Community.Zabbix.Agent', 'Community.Zabbix.Proxy') {
    $data = Import-PowerShellDataFile -Path (Join-Path $Stage "$name/$name.psd1")
    $label = [string]$data.PrivateData.PSData['Prerelease']
    if ($label) { "$($data.ModuleVersion)-$label" } else { [string]$data.ModuleVersion }
}) | Sort-Object -Unique)
if ($versions.Count -ne 1) { throw "Test-ZbxModuleInstall: the staged manifests name different versions ($($versions -join ', '))." }
$staged = $versions[0]
$prerelease = $staged.Contains('-')

$sandbox = Join-Path ([IO.Path]::GetTempPath()) "zbx-install-$([guid]::NewGuid().ToString('n'))"
New-Item -ItemType Directory -Path (Join-Path $sandbox 'feed') | Out-Null
$repository = "ZbxLocal-$([guid]::NewGuid().ToString('n'))"
$check = {
    param($Stage, $Feed, $Repository, $Publish, $Prerelease)
    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'
    Register-PSResourceRepository -Name $Repository -Uri $Feed -Trusted
    try {
        # As the release publishes, and then again, as a release run a second time does: nothing is published twice.
        $first = @(& $Publish -Stage $Stage -Repository $Repository -RetrySeconds 0)
        if (@($first | Where-Object Published).Count -ne 3) { throw "The first publish published $(@($first | Where-Object Published).Count) of the 3 modules." }
        $second = @(& $Publish -Stage $Stage -Repository $Repository -RetrySeconds 0)
        if (@($second | Where-Object Published).Count -ne 0) { throw "A second publish published $(@($second | Where-Object Published | ForEach-Object Module) -join ', ') again; it leaves out what the repository holds." }
        # Only the user scope from here on: the staged folders must not satisfy the dependency.
        if (($env:PSModulePath -split [IO.Path]::PathSeparator) -contains $Stage) { throw 'The staged folder is still on PSModulePath after the publish.' }
        # As a user installs: a prerelease only when asked for one, and one module a call, as the install page shows
        # them. (PSResourceGet 1.3.1 also fails one call that names both: it finds their shared dependency for the first
        # and reports it missing for the second.) The first call must bring Community.Zabbix with it.
        Install-PSResource -Name Community.Zabbix.Agent -Repository $Repository -Prerelease:$Prerelease -Scope CurrentUser -TrustRepository -Quiet
        if (@(Get-InstalledPSResource -Scope CurrentUser | ForEach-Object Name) -notcontains 'Community.Zabbix') { throw 'Installing Community.Zabbix.Agent did not install Community.Zabbix, its dependency.' }
        Install-PSResource -Name Community.Zabbix.Proxy -Repository $Repository -Prerelease:$Prerelease -Scope CurrentUser -TrustRepository -Quiet
        $installed = @(Get-InstalledPSResource -Scope CurrentUser | Sort-Object Name)
        foreach ($module in 'Community.Zabbix.Agent', 'Community.Zabbix.Proxy') {
            Import-Module $module
            $loaded = Get-Module $module
            if ($loaded.ModuleBase.StartsWith($Stage)) { throw "$module was imported from the staged folder, not the installed one." }
        }
        if (-not (Get-Module Community.Zabbix)) { throw 'Importing Community.Zabbix.Agent and Community.Zabbix.Proxy did not import Community.Zabbix.' }
        $installed | ForEach-Object { [pscustomobject]@{ Name = $_.Name; Version = "$($_.Version)$(if ($_.Prerelease) { "-$($_.Prerelease)" })" } }
    }
    finally { Unregister-PSResourceRepository -Name $Repository }
}

$saved = @{}
$variables = @{
    HOME            = $sandbox
    # Their defaults under HOME: PSResourceGet installs to HOME/.local/share/powershell/Modules whatever XDG_DATA_HOME
    # says, and pwsh's user module path follows XDG_DATA_HOME, so the two must agree.
    XDG_CONFIG_HOME = Join-Path $sandbox '.config'
    XDG_DATA_HOME   = Join-Path $sandbox '.local/share'
    XDG_CACHE_HOME  = Join-Path $sandbox '.cache'
}
# .NET resolves a special folder only when it exists (an empty path otherwise, which PSResourceGet would read as a
# folder relative to the working directory), so the sandbox's are created first and the child starts inside it.
$variables.Values | Where-Object { $_ -ne $sandbox } | ForEach-Object { New-Item -ItemType Directory -Path $_ | Out-Null }
Push-Location $sandbox
try {
    foreach ($name in $variables.Keys) {
        $saved[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $variables[$name])
    }
    # The child's PSModulePath is its own default (the sandboxed user scope and the installation's modules), not the
    # caller's, which may hold a build's module folders.
    $saved['PSModulePath'] = $env:PSModulePath
    $env:PSModulePath = $null
    $installed = & pwsh -NoProfile -NonInteractive -Command $check -args $Stage, (Join-Path $sandbox 'feed'), $repository, (Join-Path $PSScriptRoot 'Publish-ZbxModules.ps1'), $prerelease
    if ($LASTEXITCODE -ne 0) { throw "Test-ZbxModuleInstall: publishing to or installing from the local repository failed (exit code $LASTEXITCODE)." }
    $installed
    $names = @($installed | ForEach-Object Name)
    foreach ($name in 'Community.Zabbix', 'Community.Zabbix.Agent', 'Community.Zabbix.Proxy') {
        if ($names -notcontains $name) { throw "Test-ZbxModuleInstall: $name was not installed." }
        $version = @($installed | Where-Object Name -eq $name | ForEach-Object Version)
        if (($version -join ', ') -ne $staged) { throw "Test-ZbxModuleInstall: $name was installed at $($version -join ', '); the stage carries $staged." }
    }
}
finally {
    Pop-Location
    foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
    Remove-Item -Recurse -Force $sandbox -ErrorAction SilentlyContinue
}
