# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Writes the repository wiki from docs/wiki/: each page, with its links pointed at the wiki or the documentation site,
    and the sidebar and footer.

.DESCRIPTION
    The wiki's pages are kept in docs/wiki/, where the tests that check the documentation read them
    (docs/adr/0036-readme-wiki-site.md). Their links are the repository's relative ones. Here, a link to another wiki page
    becomes that page's name, a link to a page the site publishes becomes its .html address, and any other link to a file
    opens it on GitHub. The sidebar lists the wiki's pages, then the site's sections. The workflow
    .github/workflows/wiki.yml runs this on every push to main that changes a page.

.PARAMETER OutputPath
    The folder to write the pages into: a clone of the wiki repository.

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
$source = Join-Path $root 'docs/wiki'
$repository = 'https://github.com/schroeder247/community-zabbix'
$logo = 'https://raw.githubusercontent.com/schroeder247/community-zabbix/main/assets/logo.svg'
if (-not $SiteUrl.EndsWith('/')) { $SiteUrl += '/' }

# The wiki's pages in the sidebar's order. A page in docs/wiki/ that is missing here, or the reverse, fails the run.
$groups = [ordered]@{
    'Do a task'   = 'PowerShell-recipes', 'DotNet-recipes', 'Cheat-sheet'
    'Choose'      = 'Choose-a-package', 'Coming-from-Zabbix-tools', 'Zabbix-versions'
    'Get unstuck' = 'Fix-a-problem', 'FAQ', 'Get-help-and-contribute'
}

# A path in the repository, resolved from the folder of the page that links to it.
function Resolve-RepositoryPath([string] $folder, [string] $path) {
    $parts = [System.Collections.Generic.List[string]]::new()
    foreach ($part in "$folder/$path".Split('/')) {
        if ($part -eq '..') { $parts.RemoveAt($parts.Count - 1) }
        elseif ($part -and $part -ne '.') { $parts.Add($part) }
    }
    $parts -join '/'
}

# Where a path in the repository is read: the wiki, the site, or GitHub. docfx.json publishes docs/reference/<module>/ at
# reference/<module>/, and the root's own documents read best beside the code.
function Get-PageLink([string] $path) {
    if ($path -match '^docs/wiki/([^/]+)\.md$') { return $Matches[1] }
    if ($path -match '^(docs/.+|api/index|samples/README)\.md$') {
        return $SiteUrl + (($path -replace '^docs/reference/(Community\.Zabbix[^/]*)/', 'reference/$1/') -replace '\.md$', '.html')
    }
    "$repository/blob/main/$path"
}

# A page's text as the wiki shows it: without the license comment, and its relative links rewritten outside code fences.
function ConvertTo-WikiPage([string] $text) {
    $text = [regex]::Replace($text.ReplaceLineEndings("`n"), '\A<!--.*?-->\n', '', 'Singleline')
    $fence = $false
    $lines = foreach ($line in $text.Split("`n")) {
        if ($line -match '^\s*```') { $fence = -not $fence }
        if ($fence) { $line; continue }
        [regex]::Replace($line, '\]\((?!https?:|mailto:|#)([^)#\s]+)(#[^)\s]+)?\)', {
                param($link)
                "]($(Get-PageLink (Resolve-RepositoryPath 'docs/wiki' $link.Groups[1].Value))$($link.Groups[2].Value))"
            })
    }
    $lines -join "`n"
}

function Get-Title([string] $page) {
    $heading = Get-Content (Join-Path $source "$page.md") | Where-Object { $_ -match '^# ' } | Select-Object -First 1
    $heading.Substring(2)
}

$pages = @('Home') + @($groups.Values | ForEach-Object { $_ })
$kept = @(Get-ChildItem $source -Filter '*.md' | ForEach-Object BaseName)
$difference = @(Compare-Object $pages $kept)
if ($difference) { throw "docs/wiki/ and this script's list of pages differ: $($difference.InputObject -join ', ')." }

$sidebar = @"
<p align="center">
  <a href="Home"><img src="$logo" alt="Community Zabbix logo" width="56"></a>
</p>

**[Home](Home)**

"@
foreach ($group in $groups.GetEnumerator()) {
    $sidebar += "`n**$($group.Key)**`n`n"
    foreach ($page in $group.Value) { $sidebar += "- [$(Get-Title $page)]($page)`n" }
}
$sidebar += @"

**[Documentation site]($SiteUrl)**

- [PowerShell path]($(Get-PageLink 'docs/powershell/README.md'))
- [.NET path]($(Get-PageLink 'docs/sdk/README.md'))
- [Commands]($(Get-PageLink 'docs/reference/Community.Zabbix/README.md'))
- [.NET API]($(Get-PageLink 'api/index.md'))
- [Samples]($(Get-PageLink 'samples/README.md'))
"@

# The warranty and trademark notices have one source, Directory.Build.props.
$props = [xml](Get-Content -Raw (Join-Path $root 'Directory.Build.props'))
$notice = 'ZabbixWarrantyNotice', 'ZabbixTrademarkNotice' | ForEach-Object { $props.SelectSingleNode("//$_").InnerText }
$footer = @"
<sub>To change a page, edit it in [docs/wiki/]($repository/tree/main/docs/wiki) and open a pull request. An edit made here is replaced on the next publish.</sub>

<sub>$($notice -join ' ')</sub>
"@

New-Item -ItemType Directory -Force -Path $OutputPath | Out-Null
foreach ($page in $pages) {
    $text = ConvertTo-WikiPage (Get-Content -Raw (Join-Path $source "$page.md"))
    # GitHub shows a page's name as its title, so the page's own first heading would repeat it.
    $text = $text -replace '\A\s*# [^\n]*\n', ''
    Set-Content -Path (Join-Path $OutputPath "$page.md") -Value $text.Trim() -Encoding utf8NoBOM
}
Set-Content -Path (Join-Path $OutputPath '_Sidebar.md') -Value $sidebar.Trim() -Encoding utf8NoBOM
Set-Content -Path (Join-Path $OutputPath '_Footer.md') -Value $footer.Trim() -Encoding utf8NoBOM
