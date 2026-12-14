# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Checks the packed .nupkg files as a consumer gets them, before anything is published.

.DESCRIPTION
    Every packable project under src/ (one with a PackageId) must have its .nupkg at the packages' version in -Packages,
    and each must hold README.md, icon.png, LICENSE, THIRD-PARTY-NOTICES.md and its SPDX SBOM
    (_manifest/spdx_2.2/manifest.spdx.json, packed with -p:ZabbixSbom=true). Each must carry a build for every target
    framework the packages build for (lib/net10.0/ and lib/net11.0/, docs/adr/0029-target-frameworks.md), and its net11.0
    dependency group must leave out the Microsoft.Extensions packages .NET 11's shared framework carries. A package whose
    project has a ConfigurationSchema.json must hold it at its root, as checked in, and buildTransitive/<tfm>/<id>.targets
    for each target framework, which adds it to a referencing project as a JsonSchemaSegment, the item an editor reads.
    Then tests/probes/Zabbix.PackageSmoke, which references every one of them by PackageReference and builds for both
    target frameworks, is copied out of the repository with the .nupkg files, restored into its own packages folder (a
    package of the same version already in the global folder can't stand in), built and run on each, and its project must
    hold each schema as a JsonSchemaSegment on each. CI's build job and the release run it after `dotnet pack`, before the
    publish job.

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

$evaluated = & dotnet msbuild (Join-Path $root 'src/Zabbix.Sdk/Zabbix.Sdk.csproj') -getProperty:PackageVersion -getProperty:TargetFrameworks
if ($LASTEXITCODE -ne 0) { throw "Test-ZbxPackages: MSBuild could not evaluate the version: $evaluated" }
$properties = ($evaluated | ConvertFrom-Json).Properties
$version = [string]$properties.PackageVersion
$frameworks = @($properties.TargetFrameworks -split ';' | Where-Object { $_ })
# The libraries .NET 11 carries in its shared framework (Learn, "Some Microsoft.Extensions packages included in shared
# framework"): a net11.0 build that still asked for one would bring a second copy a consumer's build warns about (NU1510).
$sharedFramework = 'Microsoft.Extensions.Caching.Abstractions', 'Microsoft.Extensions.Configuration.Abstractions',
    'Microsoft.Extensions.DependencyInjection.Abstractions', 'Microsoft.Extensions.Diagnostics.Abstractions',
    'Microsoft.Extensions.FileProviders.Abstractions', 'Microsoft.Extensions.Hosting.Abstractions',
    'Microsoft.Extensions.Logging.Abstractions', 'Microsoft.Extensions.Options', 'Microsoft.Extensions.Primitives'

$probe = Join-Path $root 'tests/probes/Zabbix.PackageSmoke'
$projects = @{}
foreach ($project in Get-ChildItem -Path (Join-Path $root 'src/*/*.csproj')) {
    $match = [regex]::Match((Get-Content -Raw -Path $project.FullName), '<PackageId>(?<id>[^<]+)</PackageId>')
    if ($match.Success) { $projects[$match.Groups['id'].Value] = $project.DirectoryName }
}
$ids = @($projects.Keys | Sort-Object)
$referenced = @([regex]::Matches((Get-Content -Raw -Path (Join-Path $probe 'Zabbix.PackageSmoke.csproj')), '<PackageReference Include="(?<id>[^"]+)"') |
    ForEach-Object { $_.Groups['id'].Value } | Sort-Object)
if (Compare-Object $ids $referenced) {
    throw "Test-ZbxPackages: the packable projects ($($ids -join ', ')) and Zabbix.PackageSmoke's references ($($referenced -join ', ')) differ; add each package to the probe."
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$required = 'README.md', 'icon.png', 'LICENSE', 'THIRD-PARTY-NOTICES.md', '_manifest/spdx_2.2/manifest.spdx.json'
$failures = [Collections.Generic.List[string]]::new()
$schemas = [Collections.Generic.List[string]]::new()
foreach ($id in $ids) {
    $package = Join-Path $Packages "$id.$version.nupkg"
    if (-not (Test-Path -Path $package)) { $failures.Add("$id.$version.nupkg is not in $Packages."); continue }
    $zip = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $entries = @($zip.Entries.FullName)
        foreach ($file in $required) { if ($entries -notcontains $file) { $failures.Add("$id.$version.nupkg has no $file.") } }
        foreach ($framework in $frameworks) {
            if (-not ($entries -like "lib/$framework/*.dll")) { $failures.Add("$id.$version.nupkg has no build for $framework (lib/$framework/).") }
        }
        $reader = [IO.StreamReader]::new($zip.GetEntry("$id.nuspec").Open())
        try { $nuspec = [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
        $net11 = @($nuspec.package.metadata.dependencies.group | Where-Object { $_.targetFramework -eq 'net11.0' })
        if ($net11.Count -ne 1) { $failures.Add("$id.$version.nupkg's nuspec has no net11.0 dependency group.") }
        foreach ($dependency in @($net11 | ForEach-Object { $_.dependency } | Where-Object { $_ } | ForEach-Object id)) {
            if ($sharedFramework -contains $dependency) { $failures.Add("$id.$version.nupkg's net11.0 group asks for $dependency, which .NET 11's shared framework carries.") }
        }
        # A package that binds rows of the Zabbix document (docs/guides/configuration.md, "Complete the keys in an editor").
        $schema = Join-Path $projects[$id] 'ConfigurationSchema.json'
        if (Test-Path -Path $schema) {
            $schemas.Add($id)
            foreach ($file in @('ConfigurationSchema.json') + @($frameworks | ForEach-Object { "buildTransitive/$_/$id.targets" })) {
                if ($entries -notcontains $file) { $failures.Add("$id.$version.nupkg has no $file.") }
            }
            $packed = $zip.GetEntry('ConfigurationSchema.json')
            if ($packed) {
                $reader = [IO.StreamReader]::new($packed.Open())
                try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
                if ($text.ReplaceLineEndings("`n") -ne (Get-Content -Raw -Path $schema).ReplaceLineEndings("`n")) {
                    $failures.Add("$id.$version.nupkg's ConfigurationSchema.json is not the one checked in.")
                }
            }
        }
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
    foreach ($framework in $frameworks) {
        & dotnet (Join-Path $work "bin/Release/$framework/Zabbix.PackageSmoke.dll") $version
        if ($LASTEXITCODE -ne 0) { throw "Test-ZbxPackages: Zabbix.PackageSmoke failed on $framework (exit code $LASTEXITCODE)." }

        # What an editor reads: each package's schema is a JsonSchemaSegment of the project that references it, on each
        # target framework (a package's buildTransitive/<tfm>/ is imported by that target's build).
        $evaluated = & dotnet msbuild (Join-Path $work 'Zabbix.PackageSmoke.csproj') -getItem:JsonSchemaSegment "-p:TargetFramework=$framework" "-p:ZabbixPackageVersion=$version" "-p:RestorePackagesPath=$(Join-Path $work 'restored')"
        if ($LASTEXITCODE -ne 0) { throw "Test-ZbxPackages: MSBuild could not evaluate Zabbix.PackageSmoke's JsonSchemaSegment items on ${framework}: $evaluated" }
        $segments = @(($evaluated | ConvertFrom-Json).Items.JsonSchemaSegment | Where-Object { Test-Path -Path $_.FullPath } | ForEach-Object FullPath)
        foreach ($id in $schemas) {
            $file = [IO.Path]::Combine($work, 'restored', $id.ToLowerInvariant(), $version.ToLowerInvariant(), 'ConfigurationSchema.json')
            if ($segments -notcontains $file) { throw "Test-ZbxPackages: $id's ConfigurationSchema.json is not a JsonSchemaSegment of Zabbix.PackageSmoke on $framework." }
        }
    }
} finally {
    Remove-Item -Path $work -Recurse -Force -ErrorAction SilentlyContinue
}
