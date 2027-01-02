# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
    Runs every Get-Help example of the three modules against a live, throwaway Zabbix server: the help scripts
    (src/Zabbix.PowerShell*/Examples/<Verb-Noun>.ps1) and the examples the generator writes for the generated commands, so
    an example that stops working fails here and not in a reader's console.

.DESCRIPTION
    Each example file is an ordinary PowerShell script: the text before the first #region is setup (a comment-based
    help block there is the command's .SYNOPSIS and .DESCRIPTION), each #region ... #endregion is one Get-Help example
    (read by Zabbix.PowerShell.HelpGen's HelpScriptParser), the text between two regions is what the next example needs,
    and the text after the last #endregion is teardown. The help shows all of it, as "Before you run the examples",
    "Before this example, run:" and "Clean up", so a reader can run an example from the page as this script runs it.
    This script runs every file, whole, in its own runspace with $ErrorActionPreference = 'Stop', after:

      1. rewriting the example vocabulary to prefixed names (every name the examples create or change is in
         $Vocabulary below, or on a "# Vocabulary: name; name" line outside the file's regions; a name is rewritten
         wherever it follows a quote, a slash or an opening parenthesis — so 'web-01', "web-*" and
         last(/web-01/app.requests) all reach the prefixed fixture);
      2. rewriting the placeholder endpoints (https://zabbix.example/api_jsonrpc.php, zabbix.example:10051) to the
         server under test and dmz-proxy.example, this machine as that server reaches it, to -HostFromServer, the
         placeholder OpenTelemetry collectors (http://localhost:4317, https://otlp.example:4318) to a loopback port
         nothing listens on, so no example's export leaves this machine or reaches a collector that happens to run
         here, and providing $token (a SecureString) from -TokenFile;
      3. connecting (Connect-ZbxServer) and creating the fixtures under their prefixed names: the example objects,
         the first region of tools/Test-ZbxHelpExamples.Fixtures.ps1, which the help prints for its readers
         (about_Community.Zabbix_Examples and the reference index). A run of every script example also checks, once,
         that the file's second region removes what the first created and that the first then runs again (the row of
         kind Fixtures), so the removal the help prints is one that works.

    The modules are imported as an installed copy has them, each from a folder of its own name on PSModulePath (links to
    the build's folders, removed when the run ends), so a runspace an example opens itself (ForEach-Object -Parallel, a
    thread job) finds their commands by name, as a reader's does.

    Trapper values: 8.0's default trapper_hosts is {$TRAPPER.ALLOWED_HOSTS} (127.0.0.1,::1), and a container server
    sees the host's sender from its NAT address, so the fixture host sets that macro to 0.0.0.0/0,::/0 (and the
    fixture items name it explicitly). A new item is accepted only after the server's configuration cache has it
    (up to CacheUpdateFrequency, 10 s by default): a file that creates an item and then sends to it must wait on the
    effect (resend until Processed is 1, or read the value back), never sleep a fixed time.

    Before each file every object whose name starts with its namespace's prefix is deleted (JSON-RPC, by id,
    dependents first), so every file starts from the fixtures again. Each file then runs in a namespace of its own
    inside that one, the namespace's prefix and the file's number (zbx-doc-ex-<8 hex>-2-17-), under which its fixtures
    and its names are created, so no file meets a name an earlier one used: 7.x keeps a deleted trigger's problems,
    under the trigger's name, until its housekeeper runs. Writes one result row per file. -Prefix carries a run id
    (zbx-doc-ex-<8 hex>-), so the fixtures and sweeps of two runs against one server never touch each other's objects;
    the run deletes only its own.

    -ThrottleLimit examples run at once, each worker in a namespace of its own: the run's prefix and the worker's
    number (zbx-doc-ex-<8 hex>-2-), under which it creates its fixtures, rewrites its examples and sweeps, so examples
    that run at the same time never see each other's objects. An example whose effect reaches past the objects it
    names cannot be kept to a namespace, so it runs alone, in the run's own prefix, before the workers start: one that
    changes a server-wide setting, creates a user directory or an MFA method (the first of each becomes the server's
    default), creates or changes a rule over every host's events, or calls Invoke-ZbxApi or Import-ZbxConfiguration
    ($AloneCommands below). An example that starts a passive agent or proxy listens on a fixed local port
    ($ListenerCommands), so only one of those runs at a time. The rows keep the examples' order. -ThrottleLimit 1 runs
    every example one at a time, in that order, in the run's own prefix.

    The generated examples (the module build writes them to -GeneratedExamplePath; Zabbix.PowerShell.HelpGen's
    GeneratedExamples) each run on their own, from the fixtures again, under the same rewriting, fixtures and
    sweep. Each first runs its setup: the example that creates the object it works on (the first example of the
    object's New- command, shown or replaced by a help script, for a Get-, Set- or Remove- example) and, before that,
    the creating example of every other object it names by that object's sample name (schema/zabbix-api.json,
    services[].help.sample), unless a fixture already has that name. The names the generated examples create are
    the objects' sample names, the names a Set- example renames an object to, and the first words of the sample
    names when an example searches by them ('Notify' or 'Notify*'). Read-Host answers a throwaway password, so an
    example that asks for one runs. A command the server's version does not have is reported as such, not as a
    failure, and an example the overlay marks with a reason (services[].help.notRun, keyed by the example's title or
    its command's verb) is reported with that reason and not run. An object whose examples need more of the lab than
    the objects they name (a host dashboard needs its template linked to the host) says so in services[].help.liveSetup,
    run as the last step of the setup. Writes one result row per example.

    The server MUST be a throwaway one: examples create, change and delete objects. Never point this at a production
    server; the lab's servers (tests/lab/lab.sh) are throwaway ones, and tests/lab/live.sh runs this against each of
    them as its examples suite.

.EXAMPLE
    pwsh -File tools/Test-ZbxHelpExamples.ps1 `
        -Uri http://localhost:18070/api_jsonrpc.php -TokenFile /tmp/zbxlab/token-18070 -Trapper 127.0.0.1:18051
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [uri]$Uri,

    [Parameter(Mandatory)]
    [string]$TokenFile,

    # The server's trapper, for the sender examples (never the lab's 10051).
    [Parameter(Mandatory)]
    [string]$Trapper,

    # The name the server uses to reach a listener on this machine, for the examples it must connect to (tests/lab/lab.sh
    # says it in ZABBIX_TEST_HOST_FROM_SERVER; host.containers.internal under rootless podman).
    [string]$HostFromServer = ($env:ZABBIX_TEST_HOST_FROM_SERVER ? $env:ZABBIX_TEST_HOST_FROM_SERVER : 'host.containers.internal'),

    # Which example files to run (cmdlet names, wildcards allowed).
    [string[]]$Cmdlet = '*',

    # What every name this run creates starts with: the examples' prefix and a run id of its own, so two runs against
    # one server never meet (tests/lab/live.sh's sweep still deletes whatever any run left under zbx-doc-ex-).
    [ValidatePattern('^zbx-')]
    [string]$Prefix = 'zbx-doc-ex-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '-',

    # The build configuration whose module folders are imported (when -ModulePath is not given).
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    # The manifests imported into each example's runspace, Community.Zabbix first (Community.Zabbix.Agent and Community.Zabbix.Proxy require it).
    [string[]]$ModulePath = @(
        (Join-Path $PSScriptRoot "../src/Zabbix.PowerShell/bin/$Configuration/net10.0/Community.Zabbix.psd1")
        (Join-Path $PSScriptRoot "../src/Zabbix.PowerShell.Agent/bin/$Configuration/net10.0/Community.Zabbix.Agent.psd1")
        (Join-Path $PSScriptRoot "../src/Zabbix.PowerShell.Proxy/bin/$Configuration/net10.0/Community.Zabbix.Proxy.psd1")
    ),

    # The example folders of the three modules.
    [string[]]$ExamplePath = @('Zabbix.PowerShell', 'Zabbix.PowerShell.Agent', 'Zabbix.PowerShell.Proxy' | ForEach-Object { Join-Path $PSScriptRoot "../src/$_/Examples" }),

    # The generated commands' examples, as the module build writes them.
    [string]$GeneratedExamplePath = (Join-Path $PSScriptRoot "../src/Zabbix.PowerShell/obj/$Configuration/net10.0/examples/generated-examples.json"),

    # The API model: each object's help words name what its generated examples create, and which are not run.
    [string]$SchemaPath = (Join-Path $PSScriptRoot '../schema/zabbix-api.json'),

    # Which examples run: the help scripts, the generated examples, or both.
    [ValidateSet('Script', 'Generated')]
    [string[]]$Kind = @('Script', 'Generated'),

    # How many examples run at once, each worker in a namespace of its own (see the description); 1 runs them one at a
    # time.
    [ValidateRange(1, 16)]
    [int]$ThrottleLimit = 4,

    # A file the result rows are also written to, as JSON (tests/lab/live.sh's examples suite reads it).
    [string]$ResultPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$clock = [Diagnostics.Stopwatch]::StartNew()

# The names the examples may use, and nothing else that creates or changes an object. Longest first, so 'web-0'
# never shadows 'web-01'. A trailing * in an example ('web-*') reaches the fixtures through the 'web-' stem.
$Vocabulary = @(
    'Linux servers', 'Web servers', 'Databases', 'Templates/Web', 'Web App', 'Operators', 'Patch window',
    'Notify on disaster', 'proxy-01', 'proxy-group-01', 'jdoe', 'web-01', 'web-02', 'db-01', 'web-', 'db-',
    'Nightly export', 'Web checkout', 'Checkout', 'Branch network', 'Pong check', 'Office map', 'Ops overview',
    'Service status', 'Mail relay', 'Reboot host', 'Business hours SLA', 'Disaster correlation',
    'Too many requests on web-01'
) | Sort-Object Length -Descending

# The token file is read once: the examples get it as a SecureString, the sweep's own JSON-RPC as the header.
$plainToken = (Get-Content $TokenFile -Raw).Trim()
$token = ConvertTo-SecureString $plainToken -AsPlainText -Force
$headers = @{ Authorization = 'Bearer ' + $plainToken }
Remove-Variable plainToken

# Dependents before what they hang off (a script limited to a host group blocks the group's delete): (type, id field,
# name field).
$SweepTypes = @(
    @('action', 'actionid', 'name'), @('correlation', 'correlationid', 'name'), @('service', 'serviceid', 'name'),
    @('sla', 'slaid', 'name'), @('maintenance', 'maintenanceid', 'name'), @('drule', 'druleid', 'name'),
    @('report', 'reportid', 'name'), @('dashboard', 'dashboardid', 'name'), @('map', 'sysmapid', 'name'),
    @('token', 'tokenid', 'name'), @('httptest', 'httptestid', 'name'), @('script', 'scriptid', 'name'),
    @('host', 'hostid', 'host'), @('template', 'templateid', 'host'),
    # What an example creates on a host or template and names from the vocabulary goes with that host or template;
    # these catch the ones on any other host. After host and template: an inherited item, trigger, graph or rule
    # cannot be deleted on its own, only with the template it comes from.
    @('trigger', 'triggerid', 'description'), @('graph', 'graphid', 'name'), @('discoveryrule', 'itemid', 'name'),
    @('item', 'itemid', 'name'), @('hostgroup', 'groupid', 'name'),
    @('templategroup', 'groupid', 'name'), @('user', 'userid', 'username'), @('usergroup', 'usrgrpid', 'name'),
    @('role', 'roleid', 'name'), @('mediatype', 'mediatypeid', 'name'), @('proxy', 'proxyid', 'name'),
    @('proxygroup', 'proxy_groupid', 'name'), @('valuemap', 'valuemapid', 'name'), @('regexp', 'regexpid', 'name'),
    @('connector', 'connectorid', 'name'), @('ceprule', 'cep_ruleid', 'name'), @('iconmap', 'iconmapid', 'name'),
    @('image', 'imageid', 'name'), @('userdirectory', 'userdirectoryid', 'name'), @('mfa', 'mfaid', 'name'),
    @('usermacro', 'globalmacroid', 'macro'), @('module', 'moduleid', 'id')
)

# The fixtures every example may assume, created under their prefixed names before each file (a script file of its
# own, so the module tests bind it statically).
# The file has two regions, which the help prints for its readers: the statements that create the objects (run before
# each example) and the ones that remove them (checked once, below).
$fixtureRegions = @([regex]::Matches((Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'Test-ZbxHelpExamples.Fixtures.ps1')), '(?ms)^#region[^\n]*\n(.*?)^#endregion') | ForEach-Object { $_.Groups[1].Value })
if ($fixtureRegions.Count -ne 2) { throw 'Test-ZbxHelpExamples.Fixtures.ps1 has two regions: create the example objects, remove them.' }
($Fixtures, $FixturesRemoval) = $fixtureRegions

# The names the fixtures create: a generated example that names one needs no setup for it.
$FixtureNames = @(
    'Linux servers', 'Web servers', 'Templates/Web', 'Web App', 'web-01', 'db-01', 'Requests', 'Status',
    'Too many requests on web-01', '{$APP.PORT}', '{$TRAPPER.ALLOWED_HOSTS}', 'Operators', 'Virtual machines',
    'Database instances'
)

# Commands whose effect reaches past the objects an example names, so an example that runs one runs alone: the
# server-wide settings (until the example's teardown puts them back, every other example would run under its change);
# the objects the server makes its default when the first one is created (the first LDAP user directory becomes the
# default directory, which cannot be deleted while another exists, and the first MFA method the default method); the
# rules over every host's events (an autoregistration action can add another example's agent host to its group and
# link its template, and a correlation can close another example's problem); and the commands that can do anything
# (Invoke-ZbxApi calls whatever method it names, and an import creates whatever its document holds). The telemetry
# commands too: the exporters serve the whole process, in which every worker's runspace lives, so while one example's
# connection exports, another endpoint is refused, and a connection another example opened meanwhile would export.
$AloneCommands = @(
    'Set-ZbxSetting', 'Set-ZbxAuthentication', 'Set-ZbxHousekeeping', 'Set-ZbxAutoregistration',
    'New-ZbxUserDirectory', 'New-ZbxMfa',
    'New-ZbxAction', 'Set-ZbxAction', 'New-ZbxCorrelation', 'Set-ZbxCorrelation', 'New-ZbxCepRule', 'Set-ZbxCepRule',
    'Invoke-ZbxApi', 'Import-ZbxConfiguration',
    'Enable-ZbxTelemetry', 'Disable-ZbxTelemetry'
)

# Where the examples' OpenTelemetry collectors are rewritten to: a loopback port that was free a moment ago, so an
# export is refused at once and nothing is sent anywhere.
$probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$probe.Start()
$Collector = 'http://127.0.0.1:' + $probe.LocalEndpoint.Port
$probe.Stop()

# Commands that listen on a local port, which the examples fix (30150, 30151, 30160): one such example at a time.
$ListenerCommands = @('Start-ZbxPassiveAgent', 'Start-ZbxPassiveProxy')

# The modules as an installed copy has them: each in a folder of its own name on PSModulePath. The build leaves a
# module in its framework folder (net10.0), which the engine's lookup of a command by name never matches, so a runspace
# an example opens itself (ForEach-Object -Parallel) would find no Zabbix command.
$installed = Join-Path ([IO.Path]::GetTempPath()) ('zbx-doc-ex-modules-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $installed
$ModulePath = @(foreach ($manifest in $ModulePath) {
    $module = [IO.Path]::GetFileNameWithoutExtension($manifest)
    $null = New-Item -ItemType ($IsWindows ? 'Junction' : 'SymbolicLink') -Path (Join-Path $installed $module) -Target (Split-Path (Resolve-Path -LiteralPath $manifest).ProviderPath -Parent)
    Join-Path $installed $module "$module.psd1"
})
$modulePathBefore = $env:PSModulePath
$env:PSModulePath = $installed + [IO.Path]::PathSeparator + $env:PSModulePath

# What one example's run needs: the rewriting, the sweep, the example runspaces and the worker. Defined here and again
# in each worker's runspace, which ForEach-Object -Parallel gives variables ($using:) but no functions. The sweep reads
# $Prefix, the namespace of the runspace it runs in; the rewriting reads $Namespace, the example's own inside it.
$Runner = {
    function ConvertTo-Runnable([string]$Text, [string[]]$Extra = @(), [string[]]$Stems = @()) {
        foreach ($word in @($Vocabulary + $Extra | Sort-Object Length -Descending)) {
            $Text = [regex]::Replace($Text, "(?<=['""/(])" + [regex]::Escape($word), { param($m) $Namespace + $m.Value })
        }
        # A stem only as a whole search word or before a wildcard: 'Server' must not reach the stock image 'Server_(96)'.
        # Never as the value of a hashtable key: Permission = 'Read' is an enumeration's name, not the stem of the
        # sample 'Read-only operators'.
        foreach ($stem in $Stems) {
            $Text = [regex]::Replace($Text, "(?<=(?<!=\s*)')" + [regex]::Escape($stem) + "(?=\*?')", { param($m) $Namespace + $m.Value })
        }
        $Text = $Text.Replace('https://zabbix.example/api_jsonrpc.php', $Uri.AbsoluteUri)
        $Text = $Text.Replace('http://localhost:4317', $Collector).Replace('https://otlp.example:4318', $Collector)
        $Text.Replace('zabbix.example:10051', $Trapper).Replace('dmz-proxy.example', $HostFromServer)
    }

    # Calls in one request: the API answers a JSON-RPC batch call by call, in order, each call in a transaction of its own.
    # Returns each call's answer, its result or its error for the caller to judge, in the calls' order.
    function Invoke-RpcBatch([object[]]$Calls) {
        $id = 0
        $body = ConvertTo-Json -InputObject @($Calls | ForEach-Object { @{ jsonrpc = '2.0'; method = $_.Method; params = $_.Params; id = ++$id } }) -Depth 8 -Compress
        # One array comes back, which Invoke-RestMethod writes as one object; a batch refused whole is one error.
        $answers = Invoke-RestMethod -Uri $Uri -Method Post -ContentType 'application/json-rpc' -Headers $headers -Body $body
        $byId = @{}
        foreach ($answer in @($answers)) {
            if ($null -eq $answer.id) { throw "batch : $($answer.error.message) $($answer.error.data)" }
            $byId[[int]$answer.id] = $answer
        }
        foreach ($n in 1..$id) { $byId[$n] }
    }

    # In rounds, each round's reads in one batch and then its deletes in another, dependents first: a delete can take a
    # later type's objects with it (a host or template its items, triggers, graphs and rules; a discovery rule what it
    # discovered), so trigger and item each start a round, read only after the round before has deleted.
    function Remove-Prefixed {
        $rounds = [System.Collections.Generic.List[object]]::new()
        foreach ($t in $SweepTypes) {
            if ($rounds.Count -eq 0 -or $t[0] -in 'trigger', 'item') { $rounds.Add([System.Collections.Generic.List[object]]::new()) }
            $rounds[$rounds.Count - 1].Add($t)
        }
        foreach ($round in $rounds) {
            $answers = @(Invoke-RpcBatch @(foreach ($t in $round) {
                ($type, $idField, $nameField) = $t
                $params = if ($type -eq 'usermacro') { @{ globalmacro = $true; output = @($idField, $nameField) } }
                          # CModule.php:49-50 (7.0, 7.4, 8.0) searches relative_path only. Check both fields before deleting.
                          elseif ($type -eq 'module') { @{ output = @('moduleid', 'id', 'relative_path'); search = @{ relative_path = "modules/$Prefix" } } }
                          else { @{ output = @($idField, $nameField); search = @{ $nameField = $Prefix } } }
                @{ Method = "$type.get"; Params = $params }
            }))
            $deletes = @(for ($i = 0; $i -lt $round.Count; $i++) {
                ($type, $idField, $nameField) = $round[$i]
                # A type this version does not have answers "Incorrect API" (-32601, Method not found); anything else is a
                # failure of the sweep itself, and a sweep that leaves objects behind would fail the next file for no reason.
                if ($answers[$i].PSObject.Properties['error']) {
                    $failure = "$type.get : $($answers[$i].error.message) $($answers[$i].error.data)"
                    if ($failure -like '*Incorrect API*' -or $failure -like '*Method not found*') { continue } else { throw $failure }
                }
                $ids = @($answers[$i].result | Where-Object {
                    if ($type -eq 'module') {
                        $_.id -cmatch ('^' + [regex]::Escape($Prefix) + '[0-9]+-inventory-report$') -and $_.relative_path -ceq "modules/$($_.id)"
                    }
                    else {
                        $_.$nameField -like "$Prefix*" -or $_.$nameField -like ('{$' + $Prefix.ToUpperInvariant().Replace('-', '_') + '*')
                    }
                } | ForEach-Object { $_.$idField })
                if ($ids.Count -eq 0) { continue }
                @{ Method = if ($type -eq 'usermacro') { 'usermacro.deleteglobal' } else { "$type.delete" }; Params = $ids }
            })
            if ($deletes.Count -eq 0) { continue }
            $answers = @(Invoke-RpcBatch $deletes)
            for ($i = 0; $i -lt $deletes.Count; $i++) {
                $answer = $answers[$i]
                if (!$answer.PSObject.Properties['error']) { continue }
                $delete = $deletes[$i]
                # The server can be activating a maintenance on a host when this sweep
                # deletes it. PostgreSQL can roll back the DELETE to resolve the deadlock.
                # Retry only that failed cleanup transaction, once. Other batch calls
                # have already committed, and errors from the example itself must stand.
                if ($delete.Method -eq 'maintenance.delete' -and
                    $answer.error.data -like '*SQL statement execution has failed*DELETE FROM maintenances WHERE maintenanceid*') {
                    Write-Verbose 'Retrying failed maintenance cleanup once'
                    Start-Sleep -Milliseconds 250
                    $answer = Invoke-RpcBatch @($delete)
                    if (!$answer.PSObject.Properties['error']) { continue }
                }
                throw "$($delete.Method) : $($answer.error.message) $($answer.error.data)"
            }
        }
    }

    # A runspace with the modules imported and connected to the server under test, its examples' $ErrorActionPreference
    # 'Stop'. With -AnswerReadHost, Read-Host answers a throwaway password (or text), as a reader would type one.
    function New-ExampleRunspace([switch]$AnswerReadHost) {
        $ps = [powershell]::Create()
        $null = $ps.AddScript({
            param($ModulePath, $Uri, $Token, $AnswerReadHost)
            $ErrorActionPreference = 'Stop'
            # Show-ZbxPage writes the address instead of opening it: a run on a desktop opens no browser tabs.
            $global:PSDefaultParameterValues['Show-ZbxPage:PassThru'] = $true
            Import-Module $ModulePath
            $null = Connect-ZbxServer -Uri $Uri -ApiToken $Token
            if ($AnswerReadHost) {
                function global:Read-Host([Parameter(Position = 0)][object]$Prompt, [switch]$AsSecureString, [switch]$MaskInput) {
                    if ($AsSecureString) { ConvertTo-SecureString 'Ex4mple-only-Passw0rd!' -AsPlainText -Force } else { 'example' }
                }
            }
        }).AddArgument($ModulePath).AddArgument($Uri).AddArgument($token).AddArgument([bool]$AnswerReadHost)
        $null = $ps.Invoke(); if ($ps.HadErrors) { $failure = $ps.Streams.Error[0]; $ps.Dispose(); throw $failure }
        $ps.Commands.Clear()
        $ps
    }

    # Runs $Text in $Runspace and returns the first error record that reached the stream (null when none did), and the
    # output count. HadErrors is also set by an error the text catches itself (try/catch, -ErrorAction SilentlyContinue)
    # and leaves no record behind, so a failure is an error record that reached the stream.
    function Invoke-ExampleText([powershell]$Runspace, [string]$Text) {
        $Runspace.Streams.ClearStreams()
        $null = $Runspace.AddScript("`$ErrorActionPreference = 'Stop'; `$token = `$args[0]`n" + $Text).AddArgument($token)
        try {
            $output = $Runspace.Invoke()
            $record = if ($Runspace.Streams.Error.Count -gt 0) { $Runspace.Streams.Error[0] } else { $null }
            [pscustomobject]@{ Error = $record; Output = @($output).Count }
        }
        catch {
            $record = if ($_.Exception.InnerException -is [System.Management.Automation.IContainsErrorRecord]) { $_.Exception.InnerException.ErrorRecord } else { $_ }
            [pscustomobject]@{ Error = $record; Output = 0 }
        }
        finally {
            $Runspace.Commands.Clear()
        }
    }

    # A method the server's version does not have: the SDK refuses it before sending (ZabbixVersionException, no Field).
    function Test-NotInVersion($Record) {
        for ($e = $Record.Exception; $e; $e = $e.InnerException) {
            if ($e.GetType().FullName -eq 'Community.Zabbix.ZabbixVersionException' -and -not $e.Field) { return $true }
        }
        $false
    }

    # Runs one example from the fixtures again and returns its result row: a help script whole, in a runspace of its own;
    # a generated example after its setup, in $Generated, the runspace the worker's generated examples share.
    function Invoke-Example($Item, [powershell]$Generated) {
        $started = [Diagnostics.Stopwatch]::StartNew()
        $row = [ordered]@{ Kind = $Item.Kind; Cmdlet = $Item.Cmdlet; Example = $Item.Example; Status = 'Passed'; Passed = $true; Output = 0; Seconds = 0; Error = $null }
        Remove-Prefixed
        # The example's names, in a namespace of its own inside the runspace's, which the sweep covers: 7.x keeps a deleted
        # trigger's problems, under its name, until the housekeeper runs, and an example that reused an earlier one's names
        # met its problem (Confirm-ZbxProblem -InputObject, by name, found two).
        $Namespace = $Prefix + "$($Item.Index)-"
        if ($Item.Kind -eq 'Script') {
            $ps = $null
            try {
                $ps = New-ExampleRunspace
                $fixtureRun = Invoke-ExampleText $ps (ConvertTo-Runnable $Fixtures)
                if ($fixtureRun.Error) { throw "fixtures: $($fixtureRun.Error)" }
                $run = Invoke-ExampleText $ps (ConvertTo-Runnable $Item.Code $Item.Extra)
                if ($run.Error) { $row.Status = 'Failed'; $row.Passed = $false; $row.Error = [string]$run.Error }
                $row.Output = $run.Output
            }
            catch {
                $row.Status = 'Failed'; $row.Passed = $false; $row.Output = 0; $row.Error = [string]$_
            }
            finally {
                if ($ps) { $ps.Dispose() }
            }
        }
        else {
            $fixtureRun = Invoke-ExampleText $Generated (ConvertTo-Runnable $Fixtures)
            if ($fixtureRun.Error) { $row.Status = 'Failed'; $row.Passed = $false; $row.Error = "fixtures: $($fixtureRun.Error)" }
            else {
                $setup = if ($Item.Setup) { Invoke-ExampleText $Generated (ConvertTo-Runnable $Item.Setup $Item.Extra $Item.Stems) }
                $run = if (-not ($setup -and $setup.Error)) { Invoke-ExampleText $Generated (ConvertTo-Runnable $Item.Code $Item.Extra $Item.Stems) }
                $failure = if ($setup -and $setup.Error) { $setup.Error; $row.Error = "setup: $($setup.Error)" } elseif ($run.Error) { $run.Error; $row.Error = [string]$run.Error }
                if ($failure -and (Test-NotInVersion $failure)) { $row.Status = 'NotInVersion' }
                elseif ($failure) { $row.Status = 'Failed'; $row.Passed = $false }
                else { $row.Output = $run.Output }
            }
        }
        $row.Seconds = [math]::Round($started.Elapsed.TotalSeconds, 1)
        [pscustomobject]$row
    }

    # Takes examples off the queues until both are empty, runs each and files its row under the example's index; one
    # from $Listeners only while no other worker runs one ($Gate). Sweeps its namespace when done, so what it leaves
    # never meets the next phase.
    function Invoke-Worker($Queue, $Listeners, [System.Threading.SemaphoreSlim]$Gate, $Rows) {
        $generated = $null
        try {
            while ($true) {
                $item = $null
                $held = $false
                if (-not $Listeners.IsEmpty -and $Gate.Wait(0)) {
                    $held = $Listeners.TryDequeue([ref]$item)
                    if (-not $held) { $null = $Gate.Release() }
                }
                if (-not $held -and -not $Queue.TryDequeue([ref]$item)) {
                    # Only listener examples are left: wait for the one that runs to end (in steps, so a stop is seen).
                    if ($Listeners.IsEmpty) { break }
                    while (-not $Gate.Wait(500)) { }
                    $held = $Listeners.TryDequeue([ref]$item)
                    if (-not $held) { $null = $Gate.Release(); break }
                }
                try {
                    if ($item.Kind -eq 'Generated' -and -not $generated) { $generated = New-ExampleRunspace -AnswerReadHost }
                    $Rows[$item.Index] = Invoke-Example $item $generated
                }
                finally {
                    if ($held) { $null = $Gate.Release() }
                }
            }
            Remove-Prefixed
        }
        finally {
            if ($generated) { $generated.Dispose() }
        }
    }
}
. $Runner

# Which commands a text runs, by the parser: a command named in a comment or a string runs nothing.
function Get-CommandName([string]$Text) {
    [System.Management.Automation.Language.Parser]::ParseInput($Text, [ref]$null, [ref]$null).FindAll({ $args[0] -is [System.Management.Automation.Language.CommandAst] }, $true) |
        ForEach-Object { $_.GetCommandName() } | Where-Object { $_ }
}

# Commands that read a database the lab's servers don't have, with the reason their help scripts are reported as excluded.
$NeedsMore = [ordered]@{}
if ($env:ZABBIX_TEST_APM -ne '1') {
    $NeedsMore['Get-ZbxApm*'] = 'requires the Zabbix 8.0 ClickHouse database (set ZABBIX_TEST_APM=1 when configured)'
}
# Help scripts that send a field a later version brought, with that version. The SDK leaves a request's fields to the server
# to judge, so on an older one the answer is the server's refusal, not a ZabbixVersionException.
$NeedsVersion = [ordered]@{ 'New-ZbxMacroConfig' = [version]'7.4' }
foreach ($apm in 'Log','Metric','Span','Trace') { $NeedsVersion["Get-ZbxApm$apm"] = [version]'8.0' }
$ServerVersion = [version](Invoke-RestMethod $Uri -Method Post -ContentType 'application/json-rpc' -Body '{"jsonrpc":"2.0","method":"apiinfo.version","params":[],"id":1}').result

# One example to run: its row's names, its text, its setup and words, and how it may share the server.
$items = [System.Collections.Generic.List[object]]::new()
# Each result row by its place in the examples' order: an excluded example's at once, the others' when they have run.
$rows = [System.Collections.Concurrent.ConcurrentDictionary[int, object]]::new()
function Add-Example([string]$ExampleKind, [string]$Command, [string]$Title, [string]$Code, [string]$Setup, [string[]]$Extra, [string[]]$Stems) {
    $names = @(Get-CommandName ($Setup + "`n" + $Code))
    $mode = if (@($names | Where-Object { $AloneCommands -contains $_ }).Count) { 'Alone' }
            elseif (@($names | Where-Object { $ListenerCommands -contains $_ }).Count) { 'Listener' }
            else { 'Shared' }
    # The seconds it waits by design (its sleeps, and a few for each loop to a deadline): the longest start first.
    $cost = ([regex]::Matches($Setup + $Code, 'Start-Sleep\s+(?:-Seconds\s+)?(\d+)\b') | ForEach-Object { [int]$_.Groups[1].Value } | Measure-Object -Sum).Sum +
        5 * [regex]::Matches($Setup + $Code, '\$deadline\b').Count
    $items.Add([pscustomobject]@{ Index = $rows.Count + $items.Count; Kind = $ExampleKind; Cmdlet = $Command; Example = $Title; Code = $Code; Setup = $Setup; Extra = $Extra; Stems = $Stems; Mode = $mode; Cost = $cost })
}

if ($Kind -contains 'Script') {
$files = Get-ChildItem $ExamplePath -Filter *.ps1 | Where-Object { $n = $_.BaseName; @($Cmdlet | Where-Object { $n -like $_ }).Count -gt 0 } | Sort-Object Name
foreach ($file in $files) {
    $text = Get-Content $file.FullName -Raw
    $extra = @([regex]::Matches($text, '(?m)^#\s*Vocabulary:\s*(.+)$') | ForEach-Object { $_.Groups[1].Value -split ';' } | ForEach-Object Trim | Where-Object { $_ })
    $missing = $NeedsMore.Keys | Where-Object { $file.BaseName -like $_ } | Select-Object -First 1
    if ($missing) {
        $rows[$rows.Count + $items.Count] = [pscustomobject][ordered]@{ Kind = 'Script'; Cmdlet = $file.BaseName; Example = ''; Status = 'Excluded'; Passed = $true; Output = 0; Seconds = 0; Error = $NeedsMore[$missing] }
        continue
    }
    if ($NeedsVersion.Contains($file.BaseName) -and $ServerVersion -lt $NeedsVersion[$file.BaseName]) {
        $rows[$rows.Count + $items.Count] = [pscustomobject][ordered]@{ Kind = 'Script'; Cmdlet = $file.BaseName; Example = ''; Status = 'NotInVersion'; Passed = $true; Output = 0; Seconds = 0; Error = "sends a field that Zabbix $($NeedsVersion[$file.BaseName]) brought" }
        continue
    }
    Add-Example 'Script' $file.BaseName '' $text '' $extra @()
}
}

if ($Kind -contains 'Generated') {
    if (-not (Test-Path $GeneratedExamplePath)) { throw "No generated examples at $GeneratedExamplePath`: build src/Zabbix.PowerShell ($Configuration) first." }
    $entries = @(Get-Content $GeneratedExamplePath -Raw | ConvertFrom-Json)
    # Each object's help words, by the command noun (the service's stem: ZabbixActionClient -> Action).
    $helpOf = @{}
    foreach ($service in (Get-Content $SchemaPath -Raw | ConvertFrom-Json).services) {
        if ($service.PSObject.Properties['help']) { $helpOf[$service.client -replace '^Zabbix|Client$', ''] = $service.help }
    }
    $sampleOf = { param($noun) $h = $helpOf[$noun]; if ($h -and $h.PSObject.Properties['sample']) { $h.sample } }
    # The first word of a sample name, as the generator's examples search by it (Notify on disaster -> Notify).
    $stemOf = { param($sample) $w = ($sample -split ' ')[0]; $cut = $w.IndexOfAny([char[]]'-./_'); if ($cut -gt 0) { $w = $w.Substring(0, $cut) }; if ($w.Length -ge 3 -and $w -match '^[\p{L}\p{Nd}]+$') { $w } }

    # What creates each object a generated example may name: the first example of its New- command, by sample name.
    $creators = [ordered]@{}
    foreach ($entry in $entries | Where-Object Cmdlet -Like 'New-Zbx*') {
        $sample = & $sampleOf $entry.Cmdlet.Substring(7)
        if ($sample -and -not $creators.Contains($sample) -and $entry.Code.Contains("'$sample'") -and $FixtureNames -notcontains $sample) {
            $creators[$sample] = $entry
        }
    }

    # The setup of an example: the creating example of each object its code names, after that example's own setup.
    function Get-ExampleSetup([string]$Code, [string]$Own, [System.Collections.Generic.List[string]]$Steps, [System.Collections.Generic.HashSet[string]]$Seen) {
        foreach ($literal in [regex]::Matches($Code, "'([^']+)'") | ForEach-Object { $_.Groups[1].Value }) {
            foreach ($sample in @($creators.Keys)) {
                $named = $literal -eq $sample -or ($literal.EndsWith('*') -and $literal.Length -gt 1 -and $sample.StartsWith($literal.TrimEnd('*'), [StringComparison]::Ordinal))
                if (-not $named -or $sample -eq $Own -or -not $Seen.Add($sample)) { continue }
                $creator = $creators[$sample]
                Get-ExampleSetup $creator.Code $sample $Steps $Seen
                $Steps.Add($creator.Code)
            }
        }
    }

    $samples = @($creators.Keys)
    $stems = @($samples | ForEach-Object { & $stemOf $_ } | Where-Object { $_ } | Sort-Object -Unique | Sort-Object Length -Descending)
    foreach ($entry in $entries | Where-Object Shown) {
        $command = $entry.Cmdlet
        if (@($Cmdlet | Where-Object { $command -like $_ }).Count -eq 0) { continue }
        ($verb, $noun) = $command -split '-Zbx', 2
        # The overlay's reason not to run an example, by its title or by its command's verb.
        $help = $helpOf[$noun]
        $notRun = if ($help -and $help.PSObject.Properties['notRun']) {
            $help.notRun.PSObject.Properties | Where-Object { $_.Name -eq $entry.Title -or $_.Name -eq $verb } | Select-Object -First 1 -ExpandProperty Value
        }
        if ($notRun) {
            $rows[$rows.Count + $items.Count] = [pscustomobject][ordered]@{ Kind = 'Generated'; Cmdlet = $command; Example = $entry.Title; Status = 'Excluded'; Passed = $true; Output = 0; Seconds = 0; Error = $notRun }
            continue
        }
        $own = & $sampleOf $noun
        $steps = [System.Collections.Generic.List[string]]::new()
        $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        if ($verb -ne 'New' -and $own -and $creators.Contains($own)) {
            $null = $seen.Add($own)
            Get-ExampleSetup $creators[$own].Code $own $steps $seen
            $steps.Add($creators[$own].Code)
        }
        Get-ExampleSetup $entry.Code ($verb -eq 'New' ? $own : $null) $steps $seen
        # What the lab needs before the object's examples run there, after the objects it names exist.
        if ($help -and $help.PSObject.Properties['liveSetup']) { $steps.Add($help.liveSetup) }
        # Every name the example and its setup create is prefixed, the names a Set- example renames to included.
        $all = @($steps) + $entry.Code
        $renames = @($all | ForEach-Object { [regex]::Matches($_, "Set-Zbx\w+[^|\n]*?-NewName '([^']+)'") } | ForEach-Object { $_.Groups[1].Value })
        $extra = @($samples + $renames | Sort-Object -Unique)
        Add-Example 'Generated' $command $entry.Title $entry.Code ($steps -join "`n") $extra $stems
    }
}

# The example objects script the help prints, as a reader runs it: create, remove, create again. The second create
# fails on whatever the removal left behind, so the removal the help shows is known to be complete.
if ($Kind -contains 'Script' -and @($Cmdlet | Where-Object { $_ -eq '*' }).Count) {
    $started = [Diagnostics.Stopwatch]::StartNew()
    $row = [ordered]@{ Kind = 'Fixtures'; Cmdlet = 'about_Community.Zabbix_Examples'; Example = 'Create, remove and create the example objects'; Status = 'Passed'; Passed = $true; Output = 0; Seconds = 0; Error = $null }
    $Namespace = $Prefix + 'objects-'
    $ps = $null
    try {
        Remove-Prefixed
        $ps = New-ExampleRunspace
        foreach ($step in $Fixtures, $FixturesRemoval, $Fixtures) {
            $run = Invoke-ExampleText $ps (ConvertTo-Runnable $step)
            if ($run.Error) { throw $run.Error }
        }
    }
    catch {
        $row.Status = 'Failed'; $row.Passed = $false; $row.Error = [string]$_
    }
    finally {
        if ($ps) { $ps.Dispose() }
        Remove-Prefixed
    }
    $row.Seconds = [math]::Round($started.Elapsed.TotalSeconds, 1)
    $rows[$rows.Count + $items.Count] = [pscustomobject]$row
}

$queue = [System.Collections.Concurrent.ConcurrentQueue[object]]::new()
$listeners = [System.Collections.Concurrent.ConcurrentQueue[object]]::new()
$gate = [System.Threading.SemaphoreSlim]::new(1, 1)
$alone = @($items | Where-Object Mode -EQ 'Alone')
if ($ThrottleLimit -eq 1) {
    foreach ($item in $items) { $queue.Enqueue($item) }
    Invoke-Worker $queue $listeners $gate $rows
}
else {
    # The examples that run alone go first, here, in the run's own prefix; the worker sweeps it before the others start.
    $aloneSeconds = $clock.Elapsed.TotalSeconds
    foreach ($item in $alone) { $queue.Enqueue($item) }
    Invoke-Worker $queue $listeners $gate $rows
    $aloneSeconds = $clock.Elapsed.TotalSeconds - $aloneSeconds
    # The rest, the longest waits first, so that the last to start are short. Before any runspace opens beside another,
    # every command the examples run is looked up once, here: fresh runspaces that first autoload the same module at the
    # same moment race in the engine's process-wide module cache, and one can find the command missing.
    $used = @($items | ForEach-Object { Get-CommandName ($_.Setup + "`n" + $_.Code) } | Where-Object { $_ -notlike '*-Zbx*' } | Sort-Object -Unique)
    if ($used.Count) { $null = Get-Command -Name $used -ErrorAction SilentlyContinue }
    foreach ($item in $items | Where-Object Mode -NE 'Alone' | Sort-Object -Stable -Descending Cost) {
        if ($item.Mode -eq 'Listener') { $listeners.Enqueue($item) } else { $queue.Enqueue($item) }
    }
    $runnerText = $Runner.ToString()
    1..$ThrottleLimit | ForEach-Object -ThrottleLimit $ThrottleLimit -Parallel {
        Set-StrictMode -Version Latest
        $ErrorActionPreference = 'Stop'
        # This worker's namespace, and its own copies of what the runner reads.
        $Prefix = $using:Prefix + "$_-"
        ($Uri, $Trapper, $HostFromServer, $Collector, $ModulePath, $Vocabulary, $SweepTypes, $Fixtures) = $using:Uri, $using:Trapper, $using:HostFromServer, $using:Collector, $using:ModulePath, $using:Vocabulary, $using:SweepTypes, $using:Fixtures
        $token = ($using:token).Copy()
        $headers = @{} + $using:headers
        . ([scriptblock]::Create($using:runnerText))
        Invoke-Worker $using:queue $using:listeners $using:gate $using:rows
    }
}
$results = @(for ($i = 0; $i -lt $rows.Count; $i++) { $rows[$i] })
Remove-Prefixed
# The links only, never what they point at.
$env:PSModulePath = $modulePathBefore
Get-ChildItem -LiteralPath $installed | ForEach-Object { [IO.Directory]::Delete($_.FullName, $false) }
[IO.Directory]::Delete($installed, $false)
if ($ResultPath) { ConvertTo-Json -InputObject @($results) -Depth 3 | Set-Content -Path $ResultPath }
# Rendered before exit: a table still waiting on the formatter's delay is lost when the script exits.
$results | Format-Table -AutoSize -Wrap | Out-String -Width 200
$results | Group-Object Kind, Status | ForEach-Object { '{0,-24} {1,4}' -f $_.Name, $_.Count } | Out-String -Width 200
$how = if ($ThrottleLimit -eq 1) { 'one at a time' } else { '{0} alone in {1:N0} s, the others {2} at a time' -f $alone.Count, $aloneSeconds, $ThrottleLimit }
'{0} examples in {1:N0} s, {2}' -f $results.Count, $clock.Elapsed.TotalSeconds, $how
if (@($results | Where-Object { -not $_.Passed }).Count -gt 0) { exit 1 }
# Said outright: a caller reads $LASTEXITCODE (tests/lab/live.sh), which an example's own native command may have set.
exit 0
