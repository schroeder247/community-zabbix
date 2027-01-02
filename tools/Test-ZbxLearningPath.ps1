# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Runs the PowerShell learning path (the chapters docs/powershell/NN-*.md) against a live, throwaway Zabbix server as a
    reader does, in the path's order: every solution of every exercise, and every sample of the chapters named by
    -SampleChapter, so a step that stops working fails here and not in a reader's console.

.DESCRIPTION
    A chapter's steps are its powershell blocks, in the order of the page. The blocks of one exercise's solution (those
    inside its <details> after <summary>Solution</summary>) are one step, named after the exercise, such as 3.1. Every
    other block of a chapter in -SampleChapter is a step of its own, named after its chapter, its section and its line,
    such as "2: Get objects (line 141)". The steps run in one runspace, one after another, as a reader runs them in one
    shell: a step uses what the ones before it created (the chapter's Start here objects, the Lab group, $token). The run
    first connects as docs/start/lab.md says, with the server's token as $token. Before a step runs, it is rewritten:

      1. the pages' addresses (http://localhost:8080/, https://zabbix.example/ and https://zabbix-dr.example/, the
         frontend; localhost:10051 and zabbix.example:10051, the trapper; agent.example, a Zabbix agent) become the
         server under test, and -Agent or, without it, a passive agent session the run starts for the purpose;
      2. every name the path creates on the server (hosts web-… and lab-… and their groups, the user jdoe, a
         maintenance, a template, ./lab-hosts.csv, and the proxy, host and host group of the sample exercise 7.1
         runs) gets -Prefix, which starts with zbx-it-, so tests/lab/live.sh's sweep finds anything a run leaves
         behind, and a run never meets an object of the same name that is someone else's;
      3. what a reader answers at the keyboard is answered: Read-Host for the API token is $token, any other
         Read-Host -AsSecureString is a password of the run's own, Show-ZbxPage gets -PassThru and Get-Help -Online is
         left out, so no browser opens on the machine that runs this.

    A step that can't run unattended doesn't run, and its row says why (Status Skipped): one that installs the modules,
    asks for a credential or needs TLS set up on the server. $Unattended below is the
    whole list. A step passes when it writes no error and its check in $Checks, if it has one, holds. Exercise 8.1
    starts from a closed connection, as its text says. Exercise 8.2's script runs as a scheduler runs it, in a pwsh
    process of its own, where Get-Secret is a stand-in that returns the server's token, so the run needs no secret vault:
    the script must exit 0, and exit 1 when its host group doesn't exist. When the path ends, the run deletes what it
    created. Writes one result row per step, and a row named "the run" if the run itself fails before or between the
    steps, so a caller that reads only the rows (tests/lab/live.sh) sees that failure too.

    The samples of chapters 6 to 8 are not among -SampleChapter's defaults: they name a second server, a container
    network, files and a plug-in folder that only the reader's machine has. Their exercises' solutions run.

    The server MUST be a throwaway one: the path creates, changes and deletes objects, acknowledges every open problem
    of severity High or Disaster, and runs agents and a proxy against it. Never point this at a production server;
    tests/lab/live.sh runs this against each of the lab's servers as its learn suite. On a server you share, name the
    steps that touch what isn't the run's own with -Exclude.

.EXAMPLE
    pwsh -File tools/Test-ZbxLearningPath.ps1 -Uri http://localhost:18070/api_jsonrpc.php -TokenFile /tmp/zbxlab/token-18070 -Trapper 127.0.0.1:18051

.EXAMPLE
    pwsh -File tools/Test-ZbxLearningPath.ps1 -Uri http://localhost:8080/ -TokenFile ./token -Trapper localhost:10051 -Agent localhost:10060 -Exclude '4.2', '4: Work with problems*'

    Against the lab of docs/start/lab.md when others use it too: its own agent answers for agent.example, and the two
    steps that acknowledge every severe problem on the server don't run.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [uri]$Uri,

    [Parameter(Mandatory)]
    [string]$TokenFile,

    # The server's trapper, which the path's agents and senders reach.
    [Parameter(Mandatory)]
    [string]$Trapper,

    # A Zabbix agent this machine may read, as host or host:port: what the path calls agent.example. Without it the run
    # starts a passive agent session of the modules' own on -AgentPort and reads that.
    [string]$Agent,

    # The port of the passive agent the run starts when -Agent is not given.
    [ValidateRange(1024, 65535)]
    [int]$AgentPort = 30149,

    # The folder of the learning path whose chapters run, in the order of their file names (01-, 02-, ...).
    [string]$Path = (Join-Path $PSScriptRoot '../docs/powershell'),

    # The chapters whose samples run as well as their exercises' solutions.
    [int[]]$SampleChapter = 1..5,

    # Steps that don't run, by name (wildcards): '4.2', '4: Work with problems*'. Their rows say Skipped.
    [string[]]$Exclude = @(),

    # What every name the run creates starts with: zbx-it-, which live.sh's sweep looks for, and a run id of its own.
    [ValidatePattern('^zbx-it-')]
    [string]$Prefix = 'zbx-it-learn-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '-',

    # The build configuration whose module folders are imported (when -ModulePath is not given).
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    # The manifests of the three modules, Community.Zabbix first (the siblings require it).
    [string[]]$ModulePath = @(
        (Join-Path $PSScriptRoot "../src/Zabbix.PowerShell/bin/$Configuration/net10.0/Community.Zabbix.psd1")
        (Join-Path $PSScriptRoot "../src/Zabbix.PowerShell.Agent/bin/$Configuration/net10.0/Community.Zabbix.Agent.psd1")
        (Join-Path $PSScriptRoot "../src/Zabbix.PowerShell.Proxy/bin/$Configuration/net10.0/Community.Zabbix.Proxy.psd1")
    ),

    # A file the result rows are also written to, as JSON (tests/lab/live.sh's learn suite reads it).
    [string]$ResultPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$clock = [Diagnostics.Stopwatch]::StartNew()
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).ProviderPath

# The frontend as the pages write it, with a closing slash: the API's address without its script.
$frontend = $Uri.AbsoluteUri -replace '[^/]+\.php$', ''

# What each step must have done, beyond writing no error. $learnOutput is what it wrote. The checks name what the path
# names, and are rewritten as the steps are.
$Checks = @{
    '2.1' = { @($learnOutput | Where-Object { $_ -is [uri] }).Count -eq 1 }
    '2.2' = { @($learnOutput | Where-Object { $_ -is [Management.Automation.CommandInfo] -and $_.Name -eq 'New-ZbxMaintenance' }).Count -eq 1 }
    '3.1' = { @(Get-ZbxHost -Group 'Lab').Count -eq 3 }
    '3.2' = { @((Get-ZbxHost -Name 'lab-web-02' -Include Tags).Tags | Where-Object { $_.Tag -eq 'role' -and $_.Value -eq 'web' }).Count -eq 1 }
    '4.1' = { @(Get-ZbxMaintenance -Name 'Lab work').Count -eq 1 }
    '4.3' = { (Get-ZbxTemplate -Name 'Lab app').Description -eq 'Kept in lab-app.yaml' -and ($learnOutput -match 'changed by hand') }
    '5.1' = { @($learnOutput | Where-Object { $_.PSObject.Properties['Clock'] -and $_.PSObject.Properties['IsSupported'] -and "$($_.Key)" -eq 'app.requests' }).Count -ge 1 }
    '6.1' = { @($learnOutput | Where-Object { $_.PSObject.Properties['IsSupported'] -and "$($_.Key)" -eq 'app.health' -and $_.Value -eq 'ok' }).Count -eq 2 }
    '6.2' = { (Get-ZbxItem -Host 'lab-db-01' -Key 'app.version').LastValue -eq '2.4.1' }
    # The proxy's host is gone by now (the solution's last block removes it): what it read is in what the solution wrote.
    # The width is named: without a terminal the host's can be -1, and a table of that width has no rows.
    '7.1' = { ($learnOutput | Out-String -Width 200) -match 'site\.http\.status\[frontend\]\s+200' -and -not (Get-ZbxProxy -Name 'sample_sites' -ErrorAction Ignore) -and -not (Get-ZbxHost -Name 'sample-sites' -ErrorAction Ignore) }
    '8.1' = { @($learnOutput | Where-Object { $_.PSObject.Properties['Items'] }).Count -eq 3 }
}

# What a step that can't run unattended holds, and why its row says Skipped. A block, not a line: a block is what a
# reader pastes.
$Unattended = [ordered]@{
    '\bInstall-PSResource\b|\bgit clone\b|\bdotnet build\b' = 'it installs or builds the modules, which the run has'
    '\bGet-Credential\b'                                    = 'it asks for a user name and a password'
    '-TrapperPsk\b|-Psk\b|-Certificate\b'                   = 'it needs TLS set up on the server, and a key or certificate file'
}

# The second block of exercise 8.2's solution shows how a scheduler starts the script, which the run does itself.
$SolutionBlocks = @{ '8.2' = 1 }

# What the run deletes when the path ends: everything the path creates on the server, by its prefixed names, whether or
# not the chapter's own Clean up ran.
$Cleanup = {
    Get-Job | Remove-Job -Force
    try { Disconnect-ZbxServer } catch { $null = $_ }
    Connect-ZbxServer -Uri 'https://zabbix.example/' -ApiToken $token -Trapper 'localhost:10051'
    # A name that isn't there is no error here: the run may have stopped before the step that creates it.
    Get-ZbxMaintenance -Name 'Lab work', 'Patch web tier' -ErrorAction Ignore | Remove-ZbxMaintenance -Confirm:$false
    Get-ZbxHost -Name 'lab-*', 'web-*', 'shop-01', 'sample-sites' -ErrorAction Ignore | Remove-ZbxHost -Confirm:$false
    Get-ZbxProxy -Name 'sample_sites' -ErrorAction Ignore | Remove-ZbxProxy -Confirm:$false
    Get-ZbxTemplate -Name 'Lab app' -ErrorAction Ignore | Remove-ZbxTemplate -Confirm:$false
    Get-ZbxHostGroup -Name 'Lab', 'Web servers', 'Database servers', 'SQL servers', 'SDK samples/Sites' -ErrorAction Ignore | Remove-ZbxHostGroup -Confirm:$false
    Get-ZbxUser -Name 'jdoe' -ErrorAction Ignore | Remove-ZbxUser -Confirm:$false
    Disconnect-ZbxServer
}

function ConvertTo-Runnable([string]$Code) {
    # The addresses. The trapper with its port first: zabbix.example alone is also the frontend's host.
    $Code = $Code.Replace('zabbix.example:10051', $Trapper).Replace('localhost:10051', $Trapper)
    $Code = $Code.Replace('http://localhost:8080/', $frontend).Replace('https://zabbix.example/', $frontend).Replace('https://zabbix-dr.example/', $frontend)
    $Code = $Code.Replace('$drToken', '$token').Replace("'agent.example'", "'$script:agentAddress'")
    # The keyboard.
    $Code = [regex]::Replace($Code, '(?m)^\s*\$token = Read-Host\b.*\r?\n', '')
    $Code = $Code.Replace("(Read-Host -AsSecureString 'API token')", '$token')
    $Code = [regex]::Replace($Code, "Read-Host -AsSecureString(?: -Prompt)? '[^']*'", "(ConvertTo-SecureString '$script:password' -AsPlainText -Force)")
    $Code = [regex]::Replace($Code, '\bShow-ZbxPage\b(?![^\r\n|]*-PassThru)', 'Show-ZbxPage -PassThru')
    $Code = [regex]::Replace($Code, '(?m)^\s*Get-Help\b.*-Online\b.*\r?\n', '')
    # The sample of exercise 7.1 is a file of the repository. It names what it creates in parameters of its own, whose
    # defaults the exercise uses, so the run gives each one by its default, which then gets the prefix as every name does.
    # The session checks the one site every server under test has, its own frontend: the sample's inventory names the
    # lab's address, and a site on the internet, which a test doesn't call.
    $sample = "& '$repository/samples/PowerShellProxy/CustomProxy.ps1'"
    $names = "-ProxyName 'sample_sites' -HostName 'sample-sites' -GroupName 'SDK samples/Sites'"
    $Code = $Code.Replace('./samples/PowerShellProxy/CustomProxy.ps1 -Setup', "$sample -Setup $names")
    $Code = $Code.Replace('./samples/PowerShellProxy/CustomProxy.ps1 -Cleanup', "$sample -Cleanup $names")
    $Code = $Code.Replace('./samples/PowerShellProxy/CustomProxy.ps1 -Server', "$sample -ProxyName 'sample_sites' -Inventory '$script:inventory' -Server")
    $Code = [regex]::Replace($Code, '(?<=-(?:Host|Name) )(sample-sites|sample_sites)\b', "'`$1'")
    # The names: one starts where a quote, a comma, a slash, a parenthesis or white space ends ('Lab', "lab-*", ,Lab in
    # the CSV, ./lab-hosts.csv, -Name web-01). The watch's name, lab, has no hyphen and stays: it names a job in the
    # runspace, not an object.
    [regex]::Replace($Code, "(?<=['"",/(\s])(?=lab-|Lab\b|web-|tmp-|shop-01|Web servers|Database servers|SQL servers|Patch web tier|jdoe|jd\*|sample-sites'|sample_sites'|SDK samples/Sites')", $Prefix)
}

# The chapters: -Filter is the file system's own pattern, which has no character classes, so a regex tells them.
function Get-LearningChapter {
    @(Get-ChildItem -LiteralPath $Path -Filter '*.md' | Where-Object Name -Match '^\d\d-.+\.md$' | Sort-Object Name)
}

# The steps, in the path's order.
function Get-LearningStep {
    foreach ($chapter in Get-LearningChapter) {
        $number = [int]$chapter.Name.Substring(0, 2)
        $section = ''; $exercise = $null; $inSolution = $false; $block = $null; $start = 0; $line = 0
        $solution = [Collections.Generic.List[string]]::new()
        foreach ($text in [IO.File]::ReadAllLines($chapter.FullName)) {
            $line++
            if ($null -ne $block) {
                if ($text -notmatch '^\s*```\s*$') { $block.Add($text); continue }
                $code = ($block -join "`n") + "`n"
                $block = $null
                if ($inSolution) { $solution.Add($code) }
                elseif ($number -in $SampleChapter) { [pscustomobject]@{ Name = "${number}: $section (line $start)"; Solution = $false; Code = @($code) } }
            }
            elseif ($text -match '^\s*```powershell\s*$') { $block = [Collections.Generic.List[string]]::new(); $start = $line }
            elseif ($text -match '^#{2,6}\s+(?<title>.+?)\s*$') { $section = $Matches.title }
            elseif ($text -match '^\*\*Exercise (?<number>\d+\.\d+):') { $exercise = $Matches.number }
            elseif ($text -match '<summary>Solution</summary>') {
                if (-not $exercise) { throw "Test-ZbxLearningPath: $($chapter.Name):$line is a solution of no exercise" }
                $inSolution = $true
            }
            elseif ($text -match '</details>' -and $inSolution) {
                # A solution ends where its <details> does: its blocks, in order, are one step.
                $blocks = @($solution)
                if ($SolutionBlocks.ContainsKey($exercise)) { $blocks = @($blocks | Select-Object -First $SolutionBlocks[$exercise]) }
                if ($blocks.Count -gt 0) { [pscustomobject]@{ Name = $exercise; Solution = $true; Code = $blocks } }
                $solution.Clear(); $inSolution = $false; $exercise = $null
            }
        }
        if ($null -ne $block) { throw "Test-ZbxLearningPath: $($chapter.Name):$start opens a block that never closes" }
    }
}

$results = [Collections.Generic.List[object]]::new()
function Add-Result([string]$Name, [string]$Status, [Diagnostics.Stopwatch]$Watch, [string]$Message) {
    $results.Add([pscustomobject]@{
        Exercise = $Name
        Passed   = $Status -ne 'Failed'
        Status   = $Status
        Seconds  = [math]::Round($Watch.Elapsed.TotalSeconds)
        Error    = $Message
    })
}

function Invoke-InRunspace([string]$Code) {
    $shell = [powershell]::Create()
    $shell.Runspace = $script:runspace
    try {
        $output = @($shell.AddScript($Code).Invoke())
        $errors = @($shell.Streams.Error | ForEach-Object { $_.ToString() })
    }
    catch {
        $output = @()
        $errors = @($_.Exception.InnerException ? $_.Exception.InnerException.Message : $_.Exception.Message)
    }
    finally { $shell.Dispose() }
    [pscustomobject]@{ Output = $output; Errors = $errors }
}

function Invoke-ScheduledScript([string]$Code) {
    # The script reads the token from a secret store (Microsoft.PowerShell.SecretManagement); here Get-Secret is a
    # stand-in that returns the server's token, so the run needs no vault and nothing from the Gallery.
    $stub = "function Get-Secret([string]`$Name) { [Net.NetworkCredential]::new('', `$env:ZBX_LEARN_TOKEN).SecurePassword }`n"
    $file = Join-Path $script:work ('scheduled-' + [guid]::NewGuid().ToString('N') + '.ps1')
    Set-Content -LiteralPath $file -Value ($stub + $Code)
    $env:ZBX_LEARN_TOKEN = $script:plainToken
    # pwsh by name, as live.sh starts it: the process running this can be another host of PowerShell, such as dotnet's.
    try { $null = & pwsh -NoProfile -NonInteractive -File $file 2>&1 }
    finally { Remove-Item Env:ZBX_LEARN_TOKEN }
    $LASTEXITCODE
}

$script:work = $null; $script:inventory = $null; $script:runspace = $null; $standIn = $null; $modulePathBefore = $env:PSModulePath
try {
    $steps = @(Get-LearningStep)
    # Every Solution section of the path is a step: a page whose markup changed must not quietly lose one.
    $expected = (Get-LearningChapter | ForEach-Object { [regex]::Matches((Get-Content -Raw -LiteralPath $_.FullName), '<summary>Solution</summary>').Count } | Measure-Object -Sum).Sum
    $found = @($steps | Where-Object Solution).Count
    if ($found -eq 0 -or $found -ne $expected) {
        throw "Test-ZbxLearningPath: found $found solutions with a powershell block in $Path, which has $expected Solution sections: give each one a powershell block, or teach the runner the page's new markup"
    }
    foreach ($check in $Checks.Keys) {
        if ($check -notin $steps.Name) { throw "Test-ZbxLearningPath: the check for $check belongs to no step of the path: the exercise was renumbered or removed" }
    }

    # The run's prefix hides a name the path must not use: a host group every new Zabbix server has. A reader who
    # follows a page that creates, renames or removes one meets an error or loses a group of their server, and the
    # prefixed run would pass all the same, so the pages are held to it before anything runs.
    $stock = 'Applications', 'Databases', 'Discovered hosts', 'Hypervisors', 'Linux servers', 'Virtual machines', 'Zabbix servers'
    $stockPattern = "\b(?:New|Set|Remove)-ZbxHostGroup\b[^|\n]*'(?:$(($stock | ForEach-Object { [regex]::Escape($_) }) -join '|'))'"
    foreach ($chapter in Get-LearningChapter) {
        # Prefixing a wildcard in the lab can hide a lesson that deletes a reader's unrelated objects.
        $wildcard = Select-String -LiteralPath $chapter.FullName -Pattern 'Get-Zbx\w+\s+-Name\s+[''"][^''"]*[*?].*\|\s*Remove-Zbx\w+\b' |
            Where-Object Line -NotMatch '-WhatIf\b' | Select-Object -First 1
        if ($wildcard) { throw "Test-ZbxLearningPath: $($chapter.Name):$($wildcard.LineNumber) deletes a wildcard selection. Keep the ids returned by New- instead." }
        $used = Select-String -LiteralPath $chapter.FullName -Pattern $stockPattern | Select-Object -First 1
        if ($used) { throw "Test-ZbxLearningPath: $($chapter.Name):$($used.LineNumber) changes a host group every Zabbix server comes with: use a name of the path's own" }
    }

    # The modules as an installed copy has them, each in a folder of its own name on PSModulePath, so the parallel
    # runspaces of exercise 8.1, the process of exercise 8.2 and the sample of exercise 7.1 find them by name, as a
    # reader's do.
    $script:work = Join-Path ([IO.Path]::GetTempPath()) ('zbx-learn-' + [guid]::NewGuid().ToString('N'))
    $installed = Join-Path $script:work 'modules'
    $null = New-Item -ItemType Directory -Path $installed
    foreach ($manifest in $ModulePath) {
        $module = [IO.Path]::GetFileNameWithoutExtension($manifest)
        $null = New-Item -ItemType ($IsWindows ? 'Junction' : 'SymbolicLink') -Path (Join-Path $installed $module) -Target (Split-Path (Resolve-Path -LiteralPath $manifest).ProviderPath -Parent)
    }
    $env:PSModulePath = $installed + [IO.Path]::PathSeparator + $env:PSModulePath

    # The batch sample updates the chapter's web-01 and creates one temporary host in the same group.
    "Name,Description", "${Prefix}web-01,batch" | Set-Content -LiteralPath (Join-Path $script:work 'hosts.csv')
    "Name,Group", "${Prefix}web-batch-01,${Prefix}Web servers" | Set-Content -LiteralPath (Join-Path $script:work 'new-hosts.csv')

    # Exercise 7.1's inventory: one site, the frontend of the server under test.
    $script:inventory = Join-Path $script:work 'inventory.json'
    Set-Content -LiteralPath $script:inventory -Value (ConvertTo-Json -Depth 3 @{ sites = @(@{ name = 'frontend'; url = $frontend }) })

    $script:plainToken = (Get-Content -Raw -LiteralPath $TokenFile).Trim()
    $token = [Net.NetworkCredential]::new('', $script:plainToken).SecurePassword
    # A password of the run's own for the user chapter 4 creates: long and mixed, as the server's default policy asks.
    $script:password = 'Zx9!' + [guid]::NewGuid().ToString('N').Substring(0, 12) + '#Lp'

    # agent.example: the caller's agent, or a passive agent session in a process of its own for as long as the run lasts.
    $script:agentAddress = $Agent
    if (-not $Agent) {
        $script:agentAddress = "127.0.0.1:$AgentPort"
        $standIn = Start-Job -ArgumentList $AgentPort -ScriptBlock {
            param($port)
            Import-Module Community.Zabbix.Agent
            Start-ZbxPassiveAgent -Name learn-agent -HostName learn-agent -AllowedPeer '127.0.0.1' -Port $port
            Wait-Event -SourceIdentifier never
        }
    }

    $script:runspace = [runspacefactory]::CreateRunspace()
    $script:runspace.Open()
    $script:runspace.SessionStateProxy.SetVariable('token', $token)
    $script:runspace.SessionStateProxy.SetVariable('ErrorActionPreference', 'Stop')
    $null = $script:runspace.SessionStateProxy.Path.SetLocation($script:work)

    try {
        $connect = Invoke-InRunspace (ConvertTo-Runnable "Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken `$token -Trapper localhost:10051")
        if ($connect.Errors) { throw "Test-ZbxLearningPath: could not connect as docs/start/lab.md does: $($connect.Errors -join '; ')" }

        foreach ($step in $steps) {
            $watch = [Diagnostics.Stopwatch]::StartNew()
            $raw = $step.Code -join "`n"
            $reason = if ($Exclude | Where-Object { $step.Name -like $_ }) { 'excluded by -Exclude' }
            elseif (-not $step.Solution) { $Unattended.Keys | Where-Object { $raw -match $_ } | ForEach-Object { $Unattended[$_] } | Select-Object -First 1 }
            if ($reason) { Add-Result $step.Name 'Skipped' $watch $reason; continue }

            if ($raw -match '\bImport-Csv hosts\.csv\b') {
                $raw += @'

$written = @(Import-Csv done.csv)
if ($written.Count -ne 1 -or $written[0].HostName -ne 'web-01' -or $written[0].Description -ne 'batch') {
    throw 'The batch did not export the updated host.'
}
$created = Get-ZbxHost -Name 'web-batch-01' -ErrorAction Stop
Remove-ZbxHost -Id $created.HostId -Confirm:$false -ErrorAction Stop
'@
            }
            $code = ConvertTo-Runnable $raw
            $problems = [Collections.Generic.List[string]]::new()
            if ($step.Name -eq '8.2') {
                $exit = Invoke-ScheduledScript $code
                if ($exit -ne 0) { $problems.Add("the script exited $exit, not 0") }
                $missing = Invoke-ScheduledScript ($code -replace [regex]::Escape("-Group '${Prefix}Lab'"), "-Group '${Prefix}no-such-group'")
                if ($missing -ne 1) { $problems.Add("the script exited $missing for a host group that doesn't exist, not 1") }
                $check = Invoke-InRunspace (ConvertTo-Runnable "@(Get-ZbxHost -Group 'Lab' | Where-Object Description -NotLike 'Checked *').Count")
                if ($check.Errors -or $check.Output[0] -ne 0) { $problems.Add("the script didn't describe every host of the group: $($check.Errors -join '; ')") }
            }
            else {
                if ($step.Name -eq '8.1') { $null = Invoke-InRunspace 'Disconnect-ZbxServer' }
                $run = Invoke-InRunspace $code
                foreach ($problem in $run.Errors) { $problems.Add($problem) }
                if (-not $run.Errors -and $Checks.ContainsKey($step.Name)) {
                    $script:runspace.SessionStateProxy.SetVariable('learnOutput', $run.Output)
                    $check = Invoke-InRunspace (ConvertTo-Runnable $Checks[$step.Name].ToString())
                    if ($check.Errors -or -not ($check.Output -and $check.Output[-1])) {
                        $problems.Add("its check failed: $($Checks[$step.Name].ToString().Trim()) $($check.Errors -join '; ')")
                    }
                }
            }
            Add-Result $step.Name ($problems.Count -eq 0 ? 'Passed' : 'Failed') $watch ($problems -join '; ')
        }
    }
    finally {
        $cleanup = Invoke-InRunspace (ConvertTo-Runnable $Cleanup.ToString())
        if ($cleanup.Errors) { Write-Warning "Test-ZbxLearningPath: the clean-up failed, and live.sh's sweep will find what is left: $($cleanup.Errors -join '; ')" }
    }
}
catch {
    # The run itself failed: a row says so, for the caller that reads only the rows.
    Add-Result 'the run' 'Failed' $clock "$($_.Exception.Message)"
}
finally {
    if ($standIn) { $standIn | Stop-Job -PassThru | Remove-Job -Force }
    if ($script:runspace) { $script:runspace.Dispose() }
    $env:PSModulePath = $modulePathBefore
    if ($script:work -and (Test-Path -LiteralPath $script:work)) {
        # The links only, never what they point at.
        Get-ChildItem -LiteralPath (Join-Path $script:work 'modules') -ErrorAction Ignore | ForEach-Object { [IO.Directory]::Delete($_.FullName, $false) }
        Remove-Item -LiteralPath $script:work -Recurse -Force
    }
}

if ($ResultPath) { ConvertTo-Json -InputObject @($results) -Depth 3 | Set-Content -Path $ResultPath }
$results | Format-Table -AutoSize -Wrap | Out-String -Width 200
$count = { param($status) @($results | Where-Object Status -EQ $status).Count }
'{0} steps in {1:N0} s against {2}: {3} passed, {4} failed, {5} skipped' -f $results.Count, $clock.Elapsed.TotalSeconds, $Uri.Authority, (& $count 'Passed'), (& $count 'Failed'), (& $count 'Skipped')
if ((& $count 'Failed') -gt 0) { exit 1 }
# Said outright: exercise 8.2 runs a script that must exit 1, and a caller reads $LASTEXITCODE (tests/lab/live.sh), which
# would still hold that 1 after a run where every step passed.
exit 0
