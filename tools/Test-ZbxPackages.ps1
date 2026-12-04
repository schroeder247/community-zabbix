# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Checks the packed .nupkg files as a consumer gets them, before anything is published.

.DESCRIPTION
    Every packable project under src/ (one with a PackageId) must have its .nupkg at the packages' version in -Packages,
    and each must hold README.md, icon.png, THIRD-PARTY-NOTICES.md and its SPDX SBOM
    (_manifest/spdx_2.2/manifest.spdx.json, packed with -p:ZabbixSbom=true). Then tests/probes/Zabbix.PackageSmoke,
    which references every one of them by PackageReference, is copied out of the repository with the .nupkg files,
    restored into its own packages folder (a package of the same version already in the global folder can't stand in),
    built and run. CI's build job and the release run it after `dotnet pack`, before the publish job.

    A version can never be pushed to nuget.org twice (Learn, "Publish a NuGet package"), so this is the last place a
    broken package can be found for free.

.EXAMPLE
    dotnet pack Zabbix.slnx --configuration Release -m:1 -p:ZabbixSbom=true --output packages
    pwsh -NoProfile -File tools/Test-ZbxPackages.ps1 -Packages packages
#>
[CmdletBinding()]
param(
    # The folder dotnet pack wrote the .nupkg files to.
    [Parameter(Mandatory)]
    [string]$Packages
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Packages = (Resolve-Path -Path $Packages).Path

$evaluated = & dotnet msbuild (Join-Path $root 'src/Zabbix.Sdk/Zabbix.Sdk.csproj') -getProperty:PackageVersion
if ($LASTEXITCODE -ne 0) { throw "Test-ZbxPackages: MSBuild could not evaluate the version: $evaluated" }
$version = [string]$evaluated.Trim()

$probe = Join-Path $root 'tests/probes/Zabbix.PackageSmoke'
$ids = @(Get-ChildItem -Path (Join-Path $root 'src/*/*.csproj') |
    ForEach-Object { [regex]::Match((Get-Content -Raw -Path $_.FullName), '<PackageId>(?<id>[^<]+)</PackageId>') } |
    Where-Object Success | ForEach-Object { $_.Groups['id'].Value } | Sort-Object)
$referenced = @([regex]::Matches((Get-Content -Raw -Path (Join-Path $probe 'Zabbix.PackageSmoke.csproj')), '<PackageReference Include="(?<id>[^"]+)"') |
    ForEach-Object { $_.Groups['id'].Value } | Sort-Object)
if (Compare-Object $ids $referenced) {
    throw "Test-ZbxPackages: the packable projects ($($ids -join ', ')) and Zabbix.PackageSmoke's references ($($referenced -join ', ')) differ; add each package to the probe."
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$required = 'README.md', 'icon.png', 'THIRD-PARTY-NOTICES.md', '_manifest/spdx_2.2/manifest.spdx.json'
$failures = [Collections.Generic.List[string]]::new()
foreach ($id in $ids) {
    $package = Join-Path $Packages "$id.$version.nupkg"
    if (-not (Test-Path -Path $package)) { $failures.Add("$id.$version.nupkg is not in $Packages."); continue }
    $zip = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $entries = @($zip.Entries.FullName)
        foreach ($file in $required) { if ($entries -notcontains $file) { $failures.Add("$id.$version.nupkg has no $file.") } }
    } finally { $zip.Dispose() }
}
if ($failures.Count) { throw "Test-ZbxPackages: $($failures -join ' ')" }

# Outside the repository, as a consumer's project is: none of its build files, central versions or lock files apply.
# global.json comes along so the same SDK restores it.
$work = Join-Path ([IO.Path]::GetTempPath()) "zbx-package-smoke-$([guid]::NewGuid().ToString('N'))"
try {
    New-Item -ItemType Directory -Path (Join-Path $work 'packages') | Out-Null
    Copy-Item -Path (Join-Path $probe '*') -Destination $work -Include '*.csproj', '*.cs', 'nuget.config'
    Copy-Item -Path (Join-Path $root 'global.json') -Destination $work
    foreach ($id in $ids) { Copy-Item -Path (Join-Path $Packages "$id.$version.nupkg") -Destination (Join-Path $work 'packages') }

    & dotnet build (Join-Path $work 'Zabbix.PackageSmoke.csproj') --configuration Release "-p:ZabbixPackageVersion=$version" "-p:RestorePackagesPath=$(Join-Path $work 'restored')"
    if ($LASTEXITCODE -ne 0) { throw "Test-ZbxPackages: Zabbix.PackageSmoke did not restore or build against the packages (exit code $LASTEXITCODE)." }
    & dotnet (Join-Path $work 'bin/Release/net10.0/Zabbix.PackageSmoke.dll') $version
    if ($LASTEXITCODE -ne 0) { throw "Test-ZbxPackages: Zabbix.PackageSmoke failed (exit code $LASTEXITCODE)." }
} finally {
    Remove-Item -Path $work -Recurse -Force -ErrorAction SilentlyContinue
}
