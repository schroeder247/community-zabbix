# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Publishes the three staged modules to a PSResource repository, leaving out each one the repository already holds at
    its version, so a release that stopped part of the way can be run again.

.DESCRIPTION
    The release's step for the PowerShell Gallery (.github/workflows/release.yml), and the one
    tools/Test-ZbxModuleInstall.ps1 runs against a local repository.

    Community.Zabbix goes first, then Community.Zabbix.Agent and Community.Zabbix.Proxy, whose packages depend on it
    (RequiredModules). The siblings skip the repository-side dependency lookup, which can miss a package the Gallery
    accepted seconds earlier; the dependency is still written into their packages. The staged folder is first on
    PSModulePath meanwhile, because Publish-PSResource validates a manifest's RequiredModules locally.

    A version can be published to the Gallery once. So before each module the repository is asked for that module at the
    staged manifest's version, and a module it holds is reported as already there and not published again: a second run
    after a failure publishes only what is missing. A try that fails, at the question or at the publish, is made again
    after a pause (the Gallery has short outages), and a publish that failed after the repository accepted the package
    counts as published.

    The output is one object per module: its name, its version, and whether this run published it.

.EXAMPLE
    pwsh -NoProfile -File tools/Publish-ZbxModules.ps1 -Stage stage -Repository PSGallery -ApiKey $env:PSGALLERY_API_KEY
#>
[CmdletBinding()]
param(
    # The folder tools/Stage-ZbxModules.ps1 staged the three module folders in.
    [Parameter(Mandatory)]
    [string]$Stage,

    # The registered PSResource repository to publish to.
    [string]$Repository = 'PSGallery',

    # The repository's API key; a local folder repository needs none.
    [string]$ApiKey,

    # How often one module is tried: the question whether the repository holds it, then the publish.
    [ValidateRange(1, 10)]
    [int]$Attempts = 3,

    # The pause between two tries.
    [ValidateRange(0, 600)]
    [int]$RetrySeconds = 30
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$Stage = (Resolve-Path -Path $Stage).Path
$modules = 'Community.Zabbix', 'Community.Zabbix.Agent', 'Community.Zabbix.Proxy'
foreach ($module in $modules) {
    if (-not (Test-Path -Path (Join-Path $Stage "$module/$module.psd1"))) { throw "Publish-ZbxModules: no $module/$module.psd1 under '$Stage'; run tools/Stage-ZbxModules.ps1 first." }
}

# Whether the repository holds the module at exactly this version. A repository that cannot be asked is an error, not a "no".
function Test-Published([string]$Name, [string]$Version, [bool]$Prerelease) {
    $found = @(Find-PSResource -Name $Name -Version $Version -Repository $Repository -Prerelease:$Prerelease -ErrorAction SilentlyContinue -ErrorVariable problems)
    foreach ($problem in $problems) {
        # No package of that name, or none at that version: the answer is "not there".
        if ($problem.FullyQualifiedErrorId -notmatch 'PackageNotFound|FindVersionFailure|FindNameFailure|ResourceNotFound') { throw $problem }
    }
    [bool]$found
}

$path = $env:PSModulePath
$env:PSModulePath = $Stage + [IO.Path]::PathSeparator + $env:PSModulePath
try {
    foreach ($module in $modules) {
        $data = Import-PowerShellDataFile -Path (Join-Path $Stage "$module/$module.psd1")
        $label = [string]$data.PrivateData.PSData['Prerelease']
        $version = if ($label) { "$($data.ModuleVersion)-$label" } else { [string]$data.ModuleVersion }
        $arguments = @{ Path = Join-Path $Stage $module; Repository = $Repository }
        if ($ApiKey) { $arguments.ApiKey = $ApiKey }
        if ($module -ne 'Community.Zabbix') { $arguments.SkipDependenciesCheck = $true }
        # One try asks the repository and, when it does not hold the version, publishes. Either step can fail in an
        # outage, and both failures are answered the same way: pause and try again. The next try's question also finds
        # a package the repository took before it failed the answer.
        $settled = $false; $tried = $false; $failure = $null
        foreach ($attempt in 1..$Attempts) {
            try {
                if (-not (Test-Published -Name $module -Version $version -Prerelease ([bool]$label))) {
                    $tried = $true
                    Publish-PSResource @arguments
                }
                $settled = $true
                break
            }
            catch {
                $failure = $_
                if ($attempt -lt $Attempts) {
                    Write-Warning "Publishing $module $version to $Repository failed ($attempt of $Attempts): $failure"
                    Start-Sleep -Seconds $RetrySeconds
                }
            }
        }
        if (-not $settled) {
            # The last try failed: the run fails with that try's error, unless the repository now says it holds the version.
            try { $settled = Test-Published -Name $module -Version $version -Prerelease ([bool]$label) } catch { $settled = $false }
            if (-not $settled) { throw $failure }
        }
        # Published by this run when it sent the package, also when the repository took it and failed the answer.
        $published = $tried
        [pscustomobject]@{ Module = $module; Version = $version; Published = $published }
    }
}
finally { $env:PSModulePath = $path }
