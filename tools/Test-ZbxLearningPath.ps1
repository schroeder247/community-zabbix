# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Runs every solution of the PowerShell learning path (the chapters docs/powershell/NN-*.md) against a live, throwaway Zabbix
    server, in the path's order, and checks what each one does, so an exercise that stops working fails here and not in a
    reader's console.

.DESCRIPTION
    Each exercise's solution is the first powershell block inside its <details> after <summary>Solution</summary>. The
    solutions run in one runspace, one after another, as a reader runs them in one shell: an exercise uses what the ones
    before it created (the Lab group, its hosts, $token). The run first connects as docs/start/lab.md says, with the
    server's token as $token. Before each solution runs, it is rewritten:

      1. the lab page's addresses (http://localhost:8080/ and https://zabbix.example/, the frontend, and localhost:10051,
         the trapper) become the server under test;
      2. every name the path creates starts with lab- or Lab ('Lab', 'lab-web-01', 'Lab app', ./lab-hosts.csv): each
         gets -Prefix, which starts with zbx-it-, so tests/lab/live.sh's sweep finds anything a run leaves behind;
      3. Show-ZbxPage gets -PassThru, so it writes the page's address rather than open a browser on the machine that
         runs this.

    An exercise passes when its solution writes no error and its check below holds. Exercise 8.1 starts from a closed
    connection, as its text says. Exercise 8.2's script runs as a scheduler runs it, in a pwsh process of its own, where
    Get-Secret is a stand-in that returns the server's token, so the run needs no secret vault: the script must exit 0,
    and exit 1 when its host group doesn't exist. When the path ends, the run deletes what it created. Writes one result
    row per exercise.

    The server MUST be a throwaway one: the path creates, changes and deletes objects, and runs agents against it. Never
    point this at a production server; tests/lab/live.sh runs this against each of the lab's servers as its learn suite.

.EXAMPLE
    pwsh -File tools/Test-ZbxLearningPath.ps1 -Uri http://localhost:18070/api_jsonrpc.php -TokenFile /tmp/zbxlab/token-18070 -Trapper 127.0.0.1:18051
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

    # The folder of the learning path whose chapters' solutions run, in the order of their file names (01-, 02-, ...).
    [string]$Path = (Join-Path $PSScriptRoot '../docs/powershell'),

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

# What each exercise must have done, beyond writing no error. $learnOutput is what its solution wrote. The checks name
# what the path names, and are rewritten as the solutions are.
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
    '8.1' = { @($learnOutput | Where-Object { $_.PSObject.Properties['Items'] }).Count -eq 3 }
}

# What the run deletes when the path ends: everything the path creates on the server, by its prefixed names.
$Cleanup = {
    Get-Job | Remove-Job -Force
    try { Disconnect-ZbxServer } catch { $null = $_ }
    Connect-ZbxServer -Uri 'https://zabbix.example/' -ApiToken $token -Trapper 'localhost:10051'
    Get-ZbxMaintenance -Name 'Lab work' | Remove-ZbxMaintenance -Confirm:$false
    Get-ZbxHost -Name 'lab-*' | Remove-ZbxHost -Confirm:$false
    Get-ZbxTemplate -Name 'Lab app' | Remove-ZbxTemplate -Confirm:$false
    Get-ZbxHostGroup -Name 'Lab' | Remove-ZbxHostGroup -Confirm:$false
    Disconnect-ZbxServer
}

function ConvertTo-Runnable([string]$Code) {
    $Code = $Code.Replace('http://localhost:8080/', $Uri.AbsoluteUri).Replace('https://zabbix.example/', $Uri.AbsoluteUri).Replace('localhost:10051', $Trapper)
    $Code = [regex]::Replace($Code, '\bShow-ZbxPage\b(?![^\r\n|]*-PassThru)', 'Show-ZbxPage -PassThru')
    # A name starts where a quote, a comma, a slash, a parenthesis or white space ends: 'Lab', "lab-*", ,Lab in the CSV,
    # ./lab-hosts.csv. The watch's name, lab, has no hyphen and stays: it names a job in the runspace, not an object.
    [regex]::Replace($Code, '(?<=[''",/(\s])(?=lab-|Lab\b)', $Prefix)
}

# The solutions, in the path's order: each exercise's first powershell block after its <summary>Solution</summary>,
# before the next exercise starts.
$chapters = @(Get-ChildItem -LiteralPath $Path -Filter '[0-9][0-9]-*.md' | Sort-Object Name)
if ($chapters.Count -eq 0) { throw "Test-ZbxLearningPath: $Path has no chapters (NN-*.md)" }
$text = ($chapters | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName }) -join "`n"

$pattern = '(?s)\*\*Exercise (?<number>\d+\.\d+):(?:(?!\*\*Exercise ).)*?<summary>Solution</summary>\s*```powershell\r?\n(?<code>.*?)```'
$solutions = @([regex]::Matches($text, $pattern) | ForEach-Object { [pscustomobject]@{ Number = $_.Groups['number'].Value; Code = $_.Groups['code'].Value } })
$expected = [regex]::Matches($text, '<summary>Solution</summary>').Count
if ($solutions.Count -eq 0 -or $solutions.Count -ne $expected) {
    throw "Test-ZbxLearningPath: found $($solutions.Count) solutions in $Path, which has $expected Solution sections: the pattern no longer matches the page"
}

# The modules as an installed copy has them, each in a folder of its own name on PSModulePath, so the parallel
# runspaces of exercise 8.1 and the process of exercise 8.2 find their commands by name, as a reader's do.
$work = Join-Path ([IO.Path]::GetTempPath()) ('zbx-learn-' + [guid]::NewGuid().ToString('N'))
$installed = Join-Path $work 'modules'
$null = New-Item -ItemType Directory -Path $installed
foreach ($manifest in $ModulePath) {
    $module = [IO.Path]::GetFileNameWithoutExtension($manifest)
    $null = New-Item -ItemType ($IsWindows ? 'Junction' : 'SymbolicLink') -Path (Join-Path $installed $module) -Target (Split-Path (Resolve-Path -LiteralPath $manifest).ProviderPath -Parent)
}
$modulePathBefore = $env:PSModulePath
$env:PSModulePath = $installed + [IO.Path]::PathSeparator + $env:PSModulePath

$plainToken = (Get-Content -Raw -LiteralPath $TokenFile).Trim()
$token = [Net.NetworkCredential]::new('', $plainToken).SecurePassword

$runspace = [runspacefactory]::CreateRunspace()
$runspace.Open()
$runspace.SessionStateProxy.SetVariable('token', $token)
$runspace.SessionStateProxy.SetVariable('ErrorActionPreference', 'Stop')
$null = $runspace.SessionStateProxy.Path.SetLocation($work)

function Invoke-InRunspace([string]$Code) {
    $shell = [powershell]::Create()
    $shell.Runspace = $runspace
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
    $file = Join-Path $work ('scheduled-' + [guid]::NewGuid().ToString('N') + '.ps1')
    Set-Content -LiteralPath $file -Value ($stub + $Code)
    $env:ZBX_LEARN_TOKEN = $plainToken
    # pwsh by name, as live.sh starts it: the process running this can be another host of PowerShell, such as dotnet's.
    try { $null = & pwsh -NoProfile -NonInteractive -File $file 2>&1 }
    finally { Remove-Item Env:ZBX_LEARN_TOKEN }
    $LASTEXITCODE
}

$results = [Collections.Generic.List[object]]::new()
try {
    $connect = Invoke-InRunspace (ConvertTo-Runnable "Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken `$token -Trapper localhost:10051")
    if ($connect.Errors) { throw "Test-ZbxLearningPath: could not connect as docs/start/lab.md does: $($connect.Errors -join '; ')" }

    foreach ($solution in $solutions) {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $code = ConvertTo-Runnable $solution.Code
        $problems = [Collections.Generic.List[string]]::new()
        if ($solution.Number -eq '8.2') {
            $exit = Invoke-ScheduledScript $code
            if ($exit -ne 0) { $problems.Add("the script exited $exit, not 0") }
            $missing = Invoke-ScheduledScript ($code -replace [regex]::Escape("-Group '${Prefix}Lab'"), "-Group '${Prefix}no-such-group'")
            if ($missing -ne 1) { $problems.Add("the script exited $missing for a host group that doesn't exist, not 1") }
            $check = Invoke-InRunspace (ConvertTo-Runnable "@(Get-ZbxHost -Group 'Lab' | Where-Object Description -NotLike 'Checked *').Count")
            if ($check.Errors -or $check.Output[0] -ne 0) { $problems.Add("the script didn't describe every host of the group: $($check.Errors -join '; ')") }
        }
        else {
            if ($solution.Number -eq '8.1') { $null = Invoke-InRunspace 'Disconnect-ZbxServer' }
            $run = Invoke-InRunspace $code
            foreach ($problem in $run.Errors) { $problems.Add($problem) }
            if (-not $run.Errors -and $Checks.ContainsKey($solution.Number)) {
                $runspace.SessionStateProxy.SetVariable('learnOutput', $run.Output)
                $check = Invoke-InRunspace (ConvertTo-Runnable $Checks[$solution.Number].ToString())
                if ($check.Errors -or -not ($check.Output -and $check.Output[-1])) {
                    $problems.Add("its check failed: $($Checks[$solution.Number].ToString().Trim()) $($check.Errors -join '; ')")
                }
            }
        }
        $results.Add([pscustomobject]@{
            Exercise = $solution.Number
            Passed   = $problems.Count -eq 0
            Status   = $problems.Count -eq 0 ? 'Passed' : 'Failed'
            Seconds  = [math]::Round($watch.Elapsed.TotalSeconds)
            Error    = $problems -join '; '
        })
    }
}
finally {
    $cleanup = Invoke-InRunspace (ConvertTo-Runnable $Cleanup.ToString())
    if ($cleanup.Errors) { Write-Warning "Test-ZbxLearningPath: the clean-up failed, and live.sh's sweep will find what is left: $($cleanup.Errors -join '; ')" }
    $runspace.Dispose()
    $env:PSModulePath = $modulePathBefore
    # The links only, never what they point at.
    Get-ChildItem -LiteralPath $installed | ForEach-Object { [IO.Directory]::Delete($_.FullName, $false) }
    Remove-Item -LiteralPath $work -Recurse -Force
}

if ($ResultPath) { ConvertTo-Json -InputObject @($results) -Depth 3 | Set-Content -Path $ResultPath }
$results | Format-Table -AutoSize -Wrap | Out-String -Width 200
'{0} exercises in {1:N0} s against {2}' -f $results.Count, $clock.Elapsed.TotalSeconds, $Uri.Authority
if (@($results | Where-Object { -not $_.Passed }).Count -gt 0) { exit 1 }
# Said outright: exercise 3.2 runs a script that must exit 1, and a caller reads $LASTEXITCODE (tests/lab/live.sh), which
# would still hold that 1 after a run where every exercise passed.
exit 0
