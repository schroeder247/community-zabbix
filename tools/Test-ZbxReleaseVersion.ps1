# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Checks that the packages, the three module manifests and (with -Tag) a release tag name one version, and returns it.

.DESCRIPTION
    The version has one source, Directory.Build.props: VersionPrefix and VersionSuffix, read through MSBuild's own
    evaluation (dotnet msbuild -getProperty), so the packages' version is what this reports. The rules:

    - The package version is VersionPrefix, followed by -VersionSuffix when a suffix is set (1.1.0-beta.1). A suffix
      is alpha.N, beta.N or rc.N, with N below 1000.
    - The assemblies' FileVersion is VersionPrefix and a fourth part that rises within the prefix: alpha.N is N, beta.N
      is 1000+N, rc.N is 2000+N, and the release is 9999. AssemblyVersion stays major.0.0.0.
    - The public-API freeze keys on whether a stable release exists: with no ZabbixPackageValidationBaseline (nothing
      on nuget.org yet) a prerelease's PublicAPI.Shipped.txt files are empty; the release commit (no suffix) and every
      version once a baseline is set hold the shipped surface in them, a prerelease such as 1.1.0-beta.1 included.
    - Every module manifest's ModuleVersion is VersionPrefix.
    - Every module manifest's PSData.Prerelease is VersionSuffix without its dots (beta.1 is beta1), because a
      PowerShell prerelease label is letters and digits only; with no suffix, no manifest carries a Prerelease.
    - Every Zabbix template in templates/ names the package version as its vendor's version, which
      tools/regenerate-templates.sh writes from the same properties.
    - A release (no VersionSuffix) has a "Package identity" section in docs/design/decisions.md: whether the id prefix is
      reserved and how the packages are signed.
    - The packages build for every .NET release in support on the day a release ships, and the modules for the runtime of
      the oldest PowerShell release in support (docs/adr/0029-target-frameworks.md, amendment). The support table below
      holds each .NET release's end of support and the PowerShell built on it: every target in ZabbixTargetFrameworks
      and ZabbixModuleTargetFramework has a row, and every manifest's PowerShellVersion is the PowerShell of the modules'
      target. With a tag, the release day (-ReleaseDate, today by default) decides: every row in support then is a
      target, no target is past its end of support, and the modules target the runtime of the oldest PowerShell in
      support.
    - A tag is v followed by the package version. A release tag is refused while a VersionSuffix is set (it would publish
      prerelease packages under a release's version); v1.1.0-beta.1 is a prerelease.
    - With a tag, CHANGELOG.md has the version's heading dated (## [1.0.0] - YYYY-MM-DD): every package's
      release notes and the GitHub release link to the changelog at the tag, which must not still say Unreleased.

    Without -Tag only the packages and the manifests are compared (the CI build job runs it that way). The output is
    the version, whether it is a prerelease, and the modules' prerelease label; the release workflow publishes with
    them and marks the GitHub release a prerelease when it is one.

.EXAMPLE
    pwsh -NoProfile -File tools/Test-ZbxReleaseVersion.ps1 -Tag v1.0.0
#>
[CmdletBinding()]
param(
    # The release tag (v<version>), with or without the leading v.
    [string]$Tag,

    # The day the release is published, today (UTC) by default. With -Tag, the targets are held to the .NET releases in
    # support on it.
    [datetime]$ReleaseDate = [datetime]::UtcNow.Date
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$evaluated = & dotnet msbuild (Join-Path $root 'src/Zabbix.Sdk/Zabbix.Sdk.csproj') -getProperty:VersionPrefix -getProperty:VersionSuffix -getProperty:PackageVersion -getProperty:FileVersion -getProperty:AssemblyVersion -getProperty:ZabbixPackageValidationBaseline -getProperty:ZabbixTargetFrameworks -getProperty:ZabbixModuleTargetFramework
if ($LASTEXITCODE -ne 0) { throw "Test-ZbxReleaseVersion: MSBuild could not evaluate the version: $evaluated" }
$properties = ($evaluated | Out-String | ConvertFrom-Json).Properties
$prefix = [string]$properties.VersionPrefix
$suffix = [string]$properties.VersionSuffix
$version = [string]$properties.PackageVersion
$baseline = [string]$properties.ZabbixPackageValidationBaseline
$expected = if ($suffix) { "$prefix-$suffix" } else { $prefix }
if ($version -ne $expected) { throw "Test-ZbxReleaseVersion: the package version is $version, not VersionPrefix-VersionSuffix ($expected)." }

$label = $suffix -replace '\.', ''
if ($label -and $label -notmatch '^[A-Za-z0-9]+$') {
    throw "Test-ZbxReleaseVersion: VersionSuffix '$suffix' without its dots ('$label') is not a PowerShell prerelease label (letters and digits only)."
}

$failures = [Collections.Generic.List[string]]::new()

# The .NET releases the packages build for: the day Microsoft's support for each ends, and the PowerShell release built on
# it. LTS releases are supported for three years and STS releases for two (.NET support policy,
# https://dotnet.microsoft.com/platform/support/policy/dotnet-core, and the eol-date of each channel in
# https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json); a PowerShell release's support follows the
# .NET it is built on (https://learn.microsoft.com/powershell/scripting/install/powershell-support-lifecycle). When a .NET
# release ships, its row comes here and its target into Directory.Build.props in one change.
$support = @(
    [pscustomobject]@{ Target = 'net10.0'; EndOfSupport = [datetime]'2028-11-14'; PowerShell = '7.6' }
    [pscustomobject]@{ Target = 'net11.0'; EndOfSupport = [datetime]'2028-11-14'; PowerShell = '7.7' }
)
$targets = @(([string]$properties.ZabbixTargetFrameworks) -split ';' | Where-Object { $_ })
$moduleTarget = [string]$properties.ZabbixModuleTargetFramework
foreach ($target in @($targets) + $moduleTarget) {
    if (@($support | ForEach-Object Target) -notcontains $target) {
        $failures.Add("$target has no row in the support table (tools/Test-ZbxReleaseVersion.ps1): add its end of support and the PowerShell built on it.")
    }
}
$moduleRow = @($support | Where-Object Target -eq $moduleTarget) | Select-Object -First 1

# FileVersion's fourth part, as Directory.Build.props derives it; a suffix of another shape has none.
$shape = [regex]::Match($suffix, '^(?<kind>alpha|beta|rc)\.(?<number>[0-9]{1,3})$')
if ($suffix -and -not $shape.Success) {
    $failures.Add("VersionSuffix '$suffix' is not alpha.N, beta.N or rc.N with N below 1000, so FileVersion cannot rise within $prefix.")
} else {
    $revision = if (-not $suffix) { 9999 } else { [int]$shape.Groups['number'].Value + @{ alpha = 0; beta = 1000; rc = 2000 }[$shape.Groups['kind'].Value] }
    $fileVersion = "$prefix.$revision"
    if ([string]$properties.FileVersion -ne $fileVersion) { $failures.Add("FileVersion is '$($properties.FileVersion)'; $version needs '$fileVersion'.") }
}
$assemblyVersion = "$(([version]$prefix).Major).0.0.0"
if ([string]$properties.AssemblyVersion -ne $assemblyVersion) { $failures.Add("AssemblyVersion is '$($properties.AssemblyVersion)'; it is the major version only, '$assemblyVersion'.") }

# Shipped.txt is empty only in a prerelease before the first stable release.
$shipped = $baseline -or -not $suffix
foreach ($file in Get-ChildItem -Path (Join-Path $root 'src/*/PublicAPI.Shipped.txt')) {
    $lines = @(Get-Content -Path $file.FullName | Where-Object { $_.Trim() -and $_.Trim() -ne '#nullable enable' })
    $relative = [IO.Path]::GetRelativePath($root, $file.FullName)
    if ($shipped -and -not $lines) {
        $failures.Add("$relative is empty, but $(if ($baseline) { "$baseline is released (ZabbixPackageValidationBaseline)" } else { "$version is a release" }): run tools/promote-public-api.sh.")
    } elseif (-not $shipped -and $lines) {
        $failures.Add("$relative has $($lines.Count) lines, but nothing is released yet (ZabbixPackageValidationBaseline is empty) and $version is a prerelease: the surface stays in PublicAPI.Unshipped.txt.")
    }
}
foreach ($manifest in 'src/Zabbix.PowerShell/Community.Zabbix.psd1', 'src/Zabbix.PowerShell.Agent/Community.Zabbix.Agent.psd1', 'src/Zabbix.PowerShell.Proxy/Community.Zabbix.Proxy.psd1') {
    $data = Import-PowerShellDataFile -Path (Join-Path $root $manifest)
    if ($data.ModuleVersion -ne $prefix) { $failures.Add("$manifest has ModuleVersion '$($data.ModuleVersion)'; VersionPrefix is '$prefix'.") }
    if ($moduleRow -and [string]$data.PowerShellVersion -ne $moduleRow.PowerShell) {
        $failures.Add("$manifest asks for PowerShell $($data.PowerShellVersion); the modules' target, $moduleTarget, is the runtime of PowerShell $($moduleRow.PowerShell).")
    }
    $prerelease = $data.PrivateData.PSData['Prerelease']
    if ([string]$prerelease -cne $label) {
        $failures.Add("$manifest has Prerelease '$prerelease'; VersionSuffix '$suffix' needs '$label' (the suffix without its dots, empty when there is no suffix).")
    }
}

# A release states the packages' identity: whether the id prefix is reserved and how the packages are signed
# (docs/design/decisions.md, "Package identity"), so a consumer's trust policy has a written answer.
if (-not $suffix) {
    $decisions = Join-Path $root 'docs/design/decisions.md'
    if (-not (Test-Path $decisions) -or -not (Select-String -Path $decisions -Pattern '^### Package identity' -Quiet)) {
        $failures.Add("docs/design/decisions.md has no '### Package identity' section; a release says whether the id prefix is reserved and how the packages are signed.")
    }
}

foreach ($template in Get-ChildItem -Path (Join-Path $root 'templates') -Filter '*.yaml' -Recurse) {
    # The vendor block as the generator writes it: "vendor:", its "name:", then "version:", quoted only when YAML needs it.
    $vendor = [regex]::Match((Get-Content -Raw -Path $template.FullName), "(?m)^\s+vendor:\r?\n\s+name: .+\r?\n\s+version: '?(?<version>[^'\r\n]+)'?\r?$")
    $relative = [IO.Path]::GetRelativePath($root, $template.FullName)
    if (-not $vendor.Success) { $failures.Add("$relative has no vendor version.") }
    elseif ($vendor.Groups['version'].Value -ne $version) {
        $failures.Add("$relative names vendor version '$($vendor.Groups['version'].Value)'; the packages' is '$version' (run tools/regenerate-templates.sh).")
    }
}

if ($Tag) {
    # A release builds for exactly the .NET releases in support on its day: a target leaves in the first release after its
    # end of support, never before, so no supported application loses its build.
    $day = $ReleaseDate.ToString('yyyy-MM-dd')
    $current = @($support | Where-Object { $ReleaseDate -le $_.EndOfSupport })
    foreach ($row in $current) {
        if ($targets -notcontains $row.Target) {
            $failures.Add("$($row.Target) is supported until $($row.EndOfSupport.ToString('yyyy-MM-dd')), so a release on $day builds for it (ZabbixTargetFrameworks).")
        }
    }
    foreach ($row in @($support | Where-Object { $ReleaseDate -gt $_.EndOfSupport -and $targets -contains $_.Target })) {
        $failures.Add("$($row.Target) left support on $($row.EndOfSupport.ToString('yyyy-MM-dd')), so a release on $day drops it (ZabbixTargetFrameworks).")
    }
    $oldest = @($current | Where-Object PowerShell | Sort-Object { [version]$_.PowerShell }) | Select-Object -First 1
    if (-not $oldest) {
        $failures.Add("no PowerShell in the support table is in support on ${day}: add the rows of the .NET releases in support.")
    } elseif ($moduleTarget -ne $oldest.Target) {
        $failures.Add("the modules target $moduleTarget, but the oldest PowerShell in support on $day, $($oldest.PowerShell), runs on $($oldest.Target) (ZabbixModuleTargetFramework).")
    }

    $tagged = $Tag -replace '^v', ''
    if ($tagged -ne $version) {
        $failures.Add($(if ($suffix -and $tagged -eq $prefix) {
            "the tag $Tag names a final release but VersionSuffix is '$suffix'; remove VersionSuffix (and the manifests' Prerelease) for the release commit, or tag v$version."
        } else {
            "the tag $Tag does not name the version $version (Directory.Build.props: VersionPrefix '$prefix', VersionSuffix '$suffix')."
        }))
    }
    $heading = "## [$version] - "
    $dated = Get-Content -Path (Join-Path $root 'CHANGELOG.md') | Where-Object { $_.StartsWith($heading, [StringComparison]::Ordinal) -and $_.Substring($heading.Length) -match '^\d{4}-\d{2}-\d{2}$' }
    if (-not $dated) {
        $failures.Add("CHANGELOG.md has no dated heading '$heading<YYYY-MM-DD>' for $version; date it in the release commit (CONTRIBUTING.md, 'Releasing').")
    }
}

if ($failures.Count) { throw "Test-ZbxReleaseVersion: $($failures -join ' ')" }
[pscustomobject]@{ Version = $version; Prerelease = [bool]$suffix; ModulePrerelease = $label; FileVersion = $fileVersion }
