# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Writes the repository wiki's navigation pages (Home.md, _Sidebar.md, _Footer.md) from the site's table of contents,
    toc.yml, so the wiki always lists what the documentation site holds.

.DESCRIPTION
    The documentation lives in docs/ and is published as one site (docs/adr/0035-documentation-structure.md). The wiki
    holds no documentation of its own: it is a map that links each entry of toc.yml to its page on the site, where a
    .md page becomes .html. The home page's chapter tables are the ones in each path's README.md, so a chapter is
    described once. GitHub strips styles from a wiki, so its look is the site's logo and colours in images and badges. The workflow .github/workflows/wiki.yml runs this on every push to main that changes
    toc.yml or a page, so the wiki never drifts from the site.

.PARAMETER OutputPath
    The folder to write the three pages into: a clone of the wiki repository.

.PARAMETER SiteUrl
    The site's address, ending with a slash.

.EXAMPLE
    ./tools/Build-ZbxWiki.ps1 -OutputPath ../community-zabbix.wiki -SiteUrl https://schroeder247.github.io/community-zabbix/
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $OutputPath,

    [Parameter(Mandatory)]
    [string] $SiteUrl
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
if (-not $SiteUrl.EndsWith('/')) { $SiteUrl += '/' }

# toc.yml uses three shapes only: "- name: X" at a depth, "href: Y" under it, and "items:" for a section. Read them by
# indentation rather than load a YAML module the runner might not have.
$sections = [System.Collections.Generic.List[object]]::new()
$current = $null
foreach ($line in Get-Content (Join-Path $root 'toc.yml')) {
    if ($line -match '^- name: (.+)$') {
        $current = [pscustomobject]@{ Name = $Matches[1].Trim(); Href = $null; Items = [System.Collections.Generic.List[object]]::new() }
        $sections.Add($current)
    }
    elseif ($line -match '^  href: (.+)$') {
        $current.Href = $Matches[1].Trim()
    }
    elseif ($line -match '^  - name: (.+)$') {
        $current.Items.Add([pscustomobject]@{ Name = $Matches[1].Trim(); Href = $null })
    }
    elseif ($line -match '^    href: (.+)$') {
        $current.Items[$current.Items.Count - 1].Href = $Matches[1].Trim()
    }
}

function Get-SiteLink([string] $href) {
    # docfx.json publishes the generated cmdlet reference from docs/reference/<module> to reference/<module>.
    $page = ($href -replace '^docs/reference/(Community\.Zabbix[^/]*)/', 'reference/$1/') -replace '\.md$', '.html'
    if ($page.EndsWith('/')) { $page += 'index.html' }
    "$SiteUrl$page"
}

$repository = 'https://github.com/schroeder247/community-zabbix'
$logo = 'https://raw.githubusercontent.com/schroeder247/community-zabbix/main/assets/logo.svg'

# The level headings ("### Beginner: ...") and the chapter tables of a path's README.md, their links pointed at the site.
function Get-ChapterTable([string] $readme) {
    $folder = $readme -replace '[^/]+$', ''
    $inChapters = $false
    foreach ($line in Get-Content (Join-Path $root $readme)) {
        if ($line -match '^## ') { $inChapters = $line -eq '## The chapters'; continue }
        if (-not $inChapters) { continue }
        if ($line -match '^### (.+)$') { ''; "**$($Matches[1])**"; '' }
        elseif ($line.StartsWith('|')) {
            [regex]::Replace($line, '\]\(([^):]+\.md)\)', { param($link) "]($(Get-SiteLink "$folder$($link.Groups[1].Value)"))" })
        }
    }
}

# The warranty and trademark notices have one source, Directory.Build.props.
$props = [xml](Get-Content -Raw (Join-Path $root 'Directory.Build.props'))
$notice = 'ZabbixWarrantyNotice', 'ZabbixTrademarkNotice' | ForEach-Object { $props.SelectSingleNode("//$_").InnerText }

$powerShell = @(Get-ChapterTable 'docs/powershell/README.md')
$dotnet = @(Get-ChapterTable 'docs/sdk/README.md')
foreach ($table in $powerShell, $dotnet) {
    if (-not ($table -match '^\| \[1\. ')) { throw 'A path README.md has no chapter table under "## The chapters".' }
}

$homePage = @"
<p align="center">
  <a href="$SiteUrl"><img src="$logo" alt="Community Zabbix logo" width="96"></a>
</p>

<h1 align="center">Community Zabbix</h1>

<p align="center">A .NET SDK and PowerShell modules for Zabbix: the JSON-RPC API, the Zabbix protocol, agents and proxies.</p>

<p align="center">
  <a href="$SiteUrl"><img src="https://img.shields.io/badge/documentation-site-d40000" alt="Documentation site"></a>
  <a href="$(Get-SiteLink 'docs/start/overview.md')"><img src="https://img.shields.io/badge/Zabbix-7.0%20%7C%207.4%20%7C%208.0-1e3a5f" alt="Zabbix 7.0, 7.4 and 8.0"></a>
  <a href="$(Get-SiteLink 'docs/start/install.md')"><img src="https://img.shields.io/badge/.NET-10%20%7C%2011-0268a6" alt=".NET 10 and 11"></a>
  <a href="$repository/blob/main/LICENSE"><img src="https://img.shields.io/badge/license-MPL--2.0-0268a6" alt="License: MPL-2.0"></a>
</p>

<p align="center">
  <b><a href="$(Get-SiteLink 'docs/powershell/01-quickstart.md')">PowerShell quickstart</a></b> &nbsp;·&nbsp;
  <b><a href="$(Get-SiteLink 'docs/sdk/01-quickstart.md')">.NET quickstart</a></b> &nbsp;·&nbsp;
  <a href="$(Get-SiteLink 'docs/start/install.md')">Install</a> &nbsp;·&nbsp;
  <a href="$repository">Source</a> &nbsp;·&nbsp;
  <a href="$repository/issues">Issues</a>
</p>

---

This wiki is a map of the [documentation site]($SiteUrl). Each link opens the page on the site.

## Where to start

| If you want to | Read |
| --- | --- |
| See what the project does and which part fits | [Overview]($(Get-SiteLink 'docs/start/overview.md')) |
| Learn how Zabbix names things | [Zabbix concepts]($(Get-SiteLink 'docs/start/zabbix-concepts.md')) |
| Administer Zabbix from a shell | [The PowerShell path]($(Get-SiteLink 'docs/powershell/README.md')) |
| Write C# against Zabbix | [The .NET path]($(Get-SiteLink 'docs/sdk/README.md')) |
| Try it without touching production | [Run a lab server]($(Get-SiteLink 'docs/start/lab.md')) |
| Fix something that fails | [Troubleshooting]($(Get-SiteLink 'docs/reference/troubleshooting.md')) |

## The PowerShell path

$(($powerShell -join "`n").Trim())

## The .NET path

$(($dotnet -join "`n").Trim())

"@

# The sections of toc.yml the tables above don't show.
$shown = 'Start', 'PowerShell path', '.NET path'
foreach ($section in $sections | Where-Object { $_.Items.Count -gt 0 -and $_.Name -notin $shown }) {
    $homePage += "`n## $($section.Name)`n`n"
    foreach ($item in $section.Items) { $homePage += "- [$($item.Name)]($(Get-SiteLink $item.Href))`n" }
}

# One collapsible group per section; the first is open.
$sidebar = @"
<p align="center">
  <a href="$SiteUrl"><img src="$logo" alt="Community Zabbix logo" width="56"></a><br>
  <b><a href="$SiteUrl">Documentation site</a></b>
</p>

"@
$open = ' open'
foreach ($section in $sections) {
    if ($section.Name -eq 'Home') { $sidebar += "`n**[Wiki home](Home)**`n"; continue }
    if ($section.Items.Count -eq 0) { $sidebar += "`n**[$($section.Name)]($(Get-SiteLink $section.Href))**`n"; continue }
    $sidebar += "`n<details$open><summary><b>$($section.Name)</b></summary>`n`n"
    foreach ($item in $section.Items) { $sidebar += "- [$($item.Name)]($(Get-SiteLink $item.Href))`n" }
    $sidebar += "`n</details>`n"
    $open = ''
}

$footer = @"
<sub>$($notice -join ' ')</sub>

<sub>Generated from [toc.yml]($repository/blob/main/toc.yml) and each path's README by tools/Build-ZbxWiki.ps1. Edits made here are replaced on the next push to main; to change a page, edit it under [docs/]($repository/tree/main/docs) and open a pull request.</sub>
"@

New-Item -ItemType Directory -Force -Path $OutputPath | Out-Null
Set-Content -Path (Join-Path $OutputPath 'Home.md') -Value $homePage.TrimEnd() -Encoding utf8NoBOM
Set-Content -Path (Join-Path $OutputPath '_Sidebar.md') -Value $sidebar.TrimEnd() -Encoding utf8NoBOM
Set-Content -Path (Join-Path $OutputPath '_Footer.md') -Value $footer -Encoding utf8NoBOM
