# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Writes the repository wiki's navigation pages (Home.md, _Sidebar.md, _Footer.md) from the site's table of contents,
    toc.yml, so the wiki always lists what the documentation site holds.

.DESCRIPTION
    The documentation lives in docs/ and is published as one site (docs/adr/0035-documentation-structure.md). The wiki
    holds no documentation of its own: it is a map that links each entry of toc.yml to its page on the site, where a
    .md page becomes .html. The workflow .github/workflows/wiki.yml runs this on every push to main that changes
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

$homePage = [System.Text.StringBuilder]::new()
[void]$homePage.AppendLine('# Community Zabbix')
[void]$homePage.AppendLine()
[void]$homePage.AppendLine('A .NET SDK and PowerShell modules for Zabbix: the JSON-RPC API, the Zabbix protocol, agents and proxies.')
[void]$homePage.AppendLine()
[void]$homePage.AppendLine("The documentation lives on the [documentation site]($SiteUrl). This wiki is a map of it: every link below opens")
[void]$homePage.AppendLine('the page on the site, so there is one copy of each page to keep accurate. To change a page, edit it under')
[void]$homePage.AppendLine("[docs/]($repository/tree/main/docs) and open a pull request.")
[void]$homePage.AppendLine()
[void]$homePage.AppendLine('## Where to start')
[void]$homePage.AppendLine()
[void]$homePage.AppendLine('| If you want to | Read |')
[void]$homePage.AppendLine('|---|---|')
[void]$homePage.AppendLine("| See what the project does and which part fits | [Overview]($(Get-SiteLink 'docs/start/overview.md')) |")
[void]$homePage.AppendLine("| Write C# against Zabbix | [The .NET path]($(Get-SiteLink 'docs/sdk/README.md')) |")
[void]$homePage.AppendLine("| Administer Zabbix from a shell | [The PowerShell path]($(Get-SiteLink 'docs/powershell/README.md')) |")
[void]$homePage.AppendLine("| Fix something that fails | [Troubleshooting]($(Get-SiteLink 'docs/reference/troubleshooting.md')) |")
[void]$homePage.AppendLine()
foreach ($section in $sections) {
    if ($section.Items.Count -eq 0) { continue }
    [void]$homePage.AppendLine("## $($section.Name)")
    [void]$homePage.AppendLine()
    foreach ($item in $section.Items) {
        [void]$homePage.AppendLine("- [$($item.Name)]($(Get-SiteLink $item.Href))")
    }
    [void]$homePage.AppendLine()
}

$sidebar = [System.Text.StringBuilder]::new()
[void]$sidebar.AppendLine("**[Documentation site]($SiteUrl)**")
[void]$sidebar.AppendLine()
foreach ($section in $sections) {
    if ($section.Items.Count -eq 0) {
        [void]$sidebar.AppendLine("- [$($section.Name)]($(Get-SiteLink $section.Href))")
        continue
    }
    [void]$sidebar.AppendLine("- **$($section.Name)**")
    foreach ($item in $section.Items) {
        [void]$sidebar.AppendLine("  - [$($item.Name)]($(Get-SiteLink $item.Href))")
    }
}

$footer = "This wiki is generated from [toc.yml]($repository/blob/main/toc.yml) by tools/Build-ZbxWiki.ps1. Edits made here are replaced on the next push to main."

New-Item -ItemType Directory -Force -Path $OutputPath | Out-Null
Set-Content -Path (Join-Path $OutputPath 'Home.md') -Value $homePage.ToString().TrimEnd() -Encoding utf8NoBOM
Set-Content -Path (Join-Path $OutputPath '_Sidebar.md') -Value $sidebar.ToString().TrimEnd() -Encoding utf8NoBOM
Set-Content -Path (Join-Path $OutputPath '_Footer.md') -Value $footer -Encoding utf8NoBOM
