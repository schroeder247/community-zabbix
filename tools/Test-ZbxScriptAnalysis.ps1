# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Runs the PowerShell Gallery's two checks on the staged modules, and the Gallery's analyzer rules on the scripts
    users copy from.

.DESCRIPTION
    The Gallery runs Test-ModuleManifest and PSScriptAnalyzer on every package it accepts, and an analyzer error must be
    addressed before it publishes (Learn, "PSScriptAnalyzer rules for the PowerShell Gallery"). This script runs both
    before the release does:

    - Test-ModuleManifest on each staged module's manifest, with the stage first on PSModulePath so a sibling's
      RequiredModules resolves to the Community.Zabbix beside it.
    - Invoke-ScriptAnalyzer -Settings PSGallery -Severity Error over the staged folders, as the Gallery runs it.
    - The same rules at Warning over the help scripts (src/*/Examples), the samples' scripts and tools/*.ps1.

    Every record fails the run, except the suppressions below: each names its rule, the files it covers and why.
    Needs PSScriptAnalyzer (CI installs a pinned version); the stage comes from tools/Stage-ZbxModules.ps1.

.EXAMPLE
    pwsh -NoProfile -File tools/Stage-ZbxModules.ps1 -Configuration Debug -Destination stage
    pwsh -NoProfile -File tools/Test-ZbxScriptAnalysis.ps1 -Stage stage
#>
[CmdletBinding()]
param(
    # The folder tools/Stage-ZbxModules.ps1 wrote the three modules to.
    [Parameter(Mandatory)]
    [string]$Stage
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Stage = (Resolve-Path -Path $Stage).Path
Import-Module PSScriptAnalyzer

# Records the analyzer reports in tools/*.ps1 that are not defects, by rule. Only the repository's own tools are
# covered; the modules, the help scripts and the sample have none.
$toolSuppressions = @{
    # The fixtures script assigns variables the help examples read when they run after it in the same runspace, and the
    # examples harness sets variables its nested functions read through PowerShell's dynamic scope; the rule sees
    # neither reader.
    PSUseDeclaredVarsMoreThanAssignments = 'tools/Test-ZbxHelpExamples.ps1', 'tools/Test-ZbxHelpExamples.Fixtures.ps1'
    # Private helpers inside the examples harness (Remove-Prefixed, New-ExampleRunspace), never exported or called by a
    # user: they act on the harness's own test objects and runspaces, where -WhatIf has no meaning.
    PSUseShouldProcessForStateChangingFunctions = 'tools/Test-ZbxHelpExamples.ps1'
}

$failures = [Collections.Generic.List[string]]::new()
$modules = 'Community.Zabbix', 'Community.Zabbix.Agent', 'Community.Zabbix.Proxy'
$path = $env:PSModulePath
try {
    $env:PSModulePath = $Stage + [IO.Path]::PathSeparator + $env:PSModulePath
    foreach ($module in $modules) {
        $manifest = Join-Path $Stage "$module/$module.psd1"
        try { $null = Test-ModuleManifest -Path $manifest -ErrorAction Stop }
        catch { $failures.Add("Test-ModuleManifest $module.psd1: $($_.Exception.Message)") }
    }
} finally { $env:PSModulePath = $path }

foreach ($module in $modules) {
    foreach ($record in Invoke-ScriptAnalyzer -Path (Join-Path $Stage $module) -Recurse -Settings PSGallery -Severity Error) {
        $failures.Add("$([IO.Path]::GetRelativePath($Stage, $record.ScriptPath)):$($record.Line) $($record.RuleName): $($record.Message)")
    }
}

$scripts = @(Get-ChildItem -Path (Join-Path $root 'src/*/Examples/*.ps1')) + @(Get-Item -Path (Join-Path $root 'samples/PowerShellProxy/CustomProxy.ps1'), (Join-Path $root 'samples/WindowsHostDiscovery/Install-Service.ps1')) + @(Get-ChildItem -Path (Join-Path $root 'tools/*.ps1'))
foreach ($script in $scripts) {
    $relative = [IO.Path]::GetRelativePath($root, $script.FullName).Replace('\', '/')
    foreach ($record in Invoke-ScriptAnalyzer -Path $script.FullName -Settings PSGallery -Severity Warning, Error) {
        if ($toolSuppressions.ContainsKey($record.RuleName) -and $toolSuppressions[$record.RuleName] -contains $relative) { continue }
        $failures.Add("${relative}:$($record.Line) $($record.RuleName): $($record.Message)")
    }
}

if ($failures.Count) { throw "Test-ZbxScriptAnalysis: $($failures.Count) record(s):`n$($failures -join "`n")" }
"Test-ZbxScriptAnalysis: $($modules.Count) manifests and $($scripts.Count) scripts pass."
