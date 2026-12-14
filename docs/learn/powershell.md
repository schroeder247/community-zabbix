<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Learn the PowerShell modules

This path takes a Zabbix administrator from a first command to agents, proxies, and unattended scripts. It has five levels, and each
builds on the ones before it. You don't need to know C#: every page and section it sends you to is written for PowerShell.

> [!NOTE]
> Writing a .NET application rather than scripts? Follow [the .NET path](dotnet.md) instead.

| Level | Stage | When you finish it, you can |
| --- | --- | --- |
| [1. Run your first commands](#level-1-run-your-first-commands) | Beginner | Connect, look around, create a host and an item, send a value, and clean up |
| [2. Manage Zabbix objects](#level-2-manage-zabbix-objects) | Beginner | Find, create, change, and remove objects in bulk through the pipeline, safely |
| [3. Send, read, and watch values](#level-3-send-read-and-watch-values) | Intermediate | Move monitoring data in and out of Zabbix, watch it change, and handle problems |
| [4. Run agents and proxies](#level-4-run-agents-and-proxies) | Intermediate | Answer item keys with scriptblocks, and run an agent or a proxy from a shell |
| [5. Automate in production](#level-5-automate-in-production) | Advanced | Keep configuration in files, run scripts unattended against several servers, and find out what went wrong |

Each level has the same parts:

- **What you'll learn:** the skills the level adds.
- **Read:** the pages, sections, and help topics to read, in order.
- **Try it:** exercises to run against a lab server, each with a solution to compare yours with.
- **Check yourself:** what you should be able to do before you move on.

## Before you start

- You use PowerShell: variables, the pipeline, `Get-Help`, and `-WhatIf`.
- You have PowerShell 7.6 or later.
- You have a Zabbix 7.0, 7.4, or 8.0 server you may change. To run one, see [Run a lab server](lab.md).
- Zabbix is new to you? Read [Zabbix concepts](concepts.md) first. It explains hosts, items, keys, and how values reach the server.

There's no release yet: build the modules from source, and import them as [Install](../INSTALL.md#from-source) shows. In
[a codespace](lab.md#use-a-codespace), they're built and installed already, beside a lab server.

> [!TIP]
> Every command has worked examples: `Get-Help <command> -Examples`. The module's concept topics are help topics too, such as
> `Get-Help about_Community.Zabbix_Pipeline`. This path links to the same text, so you can read it before you install.

## Level 1: Run your first commands

**Stage:** Beginner. **Before it:** [Before you start](#before-you-start).

### What you'll learn

- Install and import the module, and connect with an API token kept as a `SecureString`.
- Read objects with `Get-` commands, and see their properties.
- Create a host group, a host, and a trapper item, and change the host through the pipeline.
- Send a value and read it back.
- Read an error, and clean up.

### Read

1. [Get started with the PowerShell module](../../src/Zabbix.PowerShell/GETTING-STARTED.md): every step, from *Connect* to *Clean up*.
2. [The PowerShell modules: Choose a module](../guides/powershell.md#choose-a-module) and [Get help](../guides/powershell.md#get-help).
3. The module in one page: [about_Community.Zabbix](../../src/Zabbix.PowerShell/en-US/about_Community.Zabbix.help.txt).

### Try it

**Exercise 1.1: Look around your server.** List the hosts in the *Zabbix servers* group as a table of their names and status. Then open
one host's latest data in the frontend.

<details>
<summary>Solution</summary>

```powershell
Get-ZbxHost -Group 'Zabbix servers' | Format-Table HostName, VisibleName, Status
Get-ZbxHost -Name 'Zabbix server' | Show-ZbxPage -View Latest
```

`-Group` takes a group's name, id, or object. In an SSH session, where no browser can open, `Show-ZbxPage` writes the address instead.

</details>

**Exercise 1.2: Find a command and learn it.** Find the commands that work with maintenance periods, and read how to create one.

<details>
<summary>Solution</summary>

```powershell
Get-Command -Module Community.Zabbix -Noun *Maintenance*
Get-Help New-ZbxMaintenance -Examples
```

Every API object has `Get-`, `New-`, `Set-`, and `Remove-` commands named after it. The
[command reference](../reference/Community.Zabbix/README.md) has the same help on the web.

</details>

### Check yourself

- Your token is never a plain string in a script or your history.
- You can find a command's name, its parameters, and an example without leaving the shell.
- You know that a host's technical name is `HostName`, and its visible name is `VisibleName`.

## Level 2: Manage Zabbix objects

**Stage:** Beginner. **Before it:** level 1.

### What you'll learn

- Connect to several servers, and choose which one a command uses.
- Select objects by name and wildcard, by a related object, with `-Filter` and `-Search`, and with related objects attached.
- Create objects from a CSV file, change and remove them through the pipeline, and set any field with `-AdditionalProperty`.
- Preview each change with `-WhatIf`, and know which commands ask before they act.
- Handle errors by their kind, and use the admin commands, such as maintenance and problem acknowledgement.

### Read

1. [The PowerShell modules](../guides/powershell.md), in order: [Connect to a server](../guides/powershell.md#connect-to-a-server),
   [Get objects](../guides/powershell.md#get-objects), [Create and change objects](../guides/powershell.md#create-and-change-objects),
   [Preview a change](../guides/powershell.md#preview-a-change), [Handle errors](../guides/powershell.md#handle-errors), and
   [Run other API methods and admin tasks](../guides/powershell.md#run-other-api-methods-and-admin-tasks).
2. The concept topics: [Sessions](../../src/Zabbix.PowerShell/en-US/about_Community.Zabbix_Sessions.help.txt),
   [Filters](../../src/Zabbix.PowerShell/en-US/about_Community.Zabbix_Filters.help.txt),
   [Properties](../../src/Zabbix.PowerShell/en-US/about_Community.Zabbix_Properties.help.txt),
   [Pipeline](../../src/Zabbix.PowerShell/en-US/about_Community.Zabbix_Pipeline.help.txt), and
   [Error handling](../../src/Zabbix.PowerShell/en-US/about_Community.Zabbix_ErrorHandling.help.txt).
3. Skim the [command reference](../reference/Community.Zabbix/README.md), to see what there is.

### Try it

**Exercise 2.1: Create hosts from a CSV file.** Create a *Lab* host group, and three hosts in it from a CSV file. Preview the
hosts first.

<details>
<summary>Solution</summary>

```powershell
New-ZbxHostGroup -Name 'Lab'
@'
Name,Group
lab-web-01,Lab
lab-web-02,Lab
lab-db-01,Lab
'@ | Set-Content ./lab-hosts.csv

Import-Csv ./lab-hosts.csv | New-ZbxHost -WhatIf
Import-Csv ./lab-hosts.csv | New-ZbxHost | Select-Object HostId, HostName
```

Each row binds by its column names, and makes one host. A column for a field without a parameter of its own goes in
`-AdditionalProperty`.

</details>

**Exercise 2.2: Tag the web hosts and link a template.** Tag the two web hosts `role` = `web`, link them to the *Linux by Zabbix agent
active* template, and list each lab host with its tags.

<details>
<summary>Solution</summary>

```powershell
Add-ZbxTag -Host 'lab-web-01', 'lab-web-02' -Name 'role' -Value 'web'
Add-ZbxHostTemplate -Host 'lab-web-01', 'lab-web-02' -Template 'Linux by Zabbix agent active'
Get-ZbxHost -Name 'lab-*' -SelectTags |
    Select-Object HostName, @{ n = 'Tags'; e = { ($_.Tags | ForEach-Object { '{0}={1}' -f $_.Tag, $_.Value }) -join ', ' } }
```

`Add-ZbxTag` keeps the tags a host already has. An active agent's template needs no interface on the host, which the CSV didn't give.

</details>

**Exercise 2.3: Put the lab in maintenance.** Put the *Lab* group in maintenance for the next hour, and keep collecting its data.

<details>
<summary>Solution</summary>

```powershell
$start = Get-Date
$window = New-ZbxMaintenanceTimePeriod -TimePeriodType Onetime -StartDate $start -Period 1h
New-ZbxMaintenance -Name 'Lab work' -Group 'Lab' -ActiveSince $start -ActiveTill $start.AddHours(1) -TimePeriod $window |
    Select-Object MaintenanceId, Name, MaintenanceType, ActiveSince, ActiveTill
```

`-ActiveSince` and `-ActiveTill` bound the maintenance, and the period inside it is a length. Data is still collected unless you pass
`-MaintenanceType Nodata`.

</details>

### Check yourself

- You preview a change with `-WhatIf` before you make it.
- You can say why `Remove-ZbxHost` asks before it deletes, and how a script skips the question.
- You can select objects with a wildcard, a related object, or `-Filter`, and say which matches exactly.
- You branch on an error's `FullyQualifiedErrorId`, not on its message.

## Level 3: Send, read, and watch values

**Stage:** Intermediate. **Before it:** level 2.

### What you'll learn

- Send values to trapper items with or without a connection, encrypted when the host requires it.
- Write values with their own times, to backfill.
- Read history and trends, and watch new values as a job.
- Read an item from an agent, as `zabbix_get` does, and ask the server for its status and queue.
- Read and acknowledge problems, and retry a call that failed.

### Read

1. [The PowerShell modules](../guides/powershell.md): [Send, read, and watch values](../guides/powershell.md#send-read-and-watch-values),
   [Retry a failed call](../guides/powershell.md#retry-a-failed-call), and
   [Open an object in the frontend](../guides/powershell.md#open-an-object-in-the-frontend).
2. [Send over TLS](../../src/Zabbix.PowerShell/GETTING-STARTED.md#send-over-tls), then the PowerShell section of
   [TLS and PSK](../guides/tls-and-psk.md#use-it-from-powershell).
3. The help for [Send-ZbxHistory](../reference/Community.Zabbix/Send-ZbxHistory.md),
   [Get-ZbxProblem](../reference/Community.Zabbix/Get-ZbxProblem.md), and
   [Confirm-ZbxProblem](../reference/Community.Zabbix/Confirm-ZbxProblem.md).
4. [Troubleshooting: The PowerShell modules](../TROUBLESHOOTING.md#the-powershell-modules).

### Try it

**Exercise 3.1: Watch what you send.** Give *lab-web-01* a trapper item, watch it, send it five values ten seconds apart, and read
them from the watch.

<details>
<summary>Solution</summary>

```powershell
Get-ZbxHost -Name 'lab-web-01' |
    New-ZbxItem -Name 'Requests' -Key 'app.requests' -Type Trapper -ValueType Unsigned -TrapperHosts '0.0.0.0/0,::/0'

$watch = Start-ZbxWatch -Name lab -Host 'lab-web-01' -Key 'app.requests' -Interval '10s'
1..5 | ForEach-Object {
    Send-ZbxData -HostName 'lab-web-01' -Key 'app.requests' -Value $_
    Start-Sleep -Seconds 10
}
Receive-Job $watch
Stop-Job $watch; Remove-Job $watch
```

The server learns about a new item at its next configuration refresh, so the first values can come back failed. Send again, or
wait a minute before you start. `0.0.0.0/0,::/0` accepts every sender, which is right only on a lab server.

</details>

**Exercise 3.2: Acknowledge the severe problems.** List the open problems of severity High or Disaster, and acknowledge them with a
message. Preview it first.

<details>
<summary>Solution</summary>

```powershell
Get-ZbxProblem -Severity High, Disaster | Select-Object EventId, Name, Severity, Time
Get-ZbxProblem -Severity High, Disaster | Confirm-ZbxProblem -Message 'Looking into it' -WhatIf
Get-ZbxProblem -Severity High, Disaster | Confirm-ZbxProblem -Message 'Looking into it'
```

A lab server may have no severe problems. Leave out `-Severity` to see them all.

</details>

### Check yourself

- You know when `Send-ZbxData` needs a connection, and when it doesn't.
- You can tell from a send's result how many values the server took.
- You know what a watch job does when a read fails, and how to stop it.
- You know which calls `-MaximumRetryCount` sends again, and which never go twice.

## Level 4: Run agents and proxies

**Stage:** Intermediate. **Before it:** level 3.

An agent answers keys. What the server asks for is configuration: the items on a host, and the templates that bring them. You
manage that with `Community.Zabbix`, as in levels 2 and 5, apart from the agent.

### What you'll learn

- Run an active or a passive agent as a session in your shell, and answer keys of your own with scriptblocks.
- Test a key without a server, and read an agent's item as the server would.
- Answer a key from the server's first check.
- Load plugins, and turn off Zabbix's own keys.
- Run an active or a passive proxy, and read a connector's stream.

### Read

1. [The PowerShell modules: Run agent and proxy sessions](../guides/powershell.md#run-agent-and-proxy-sessions), and its sections
   [Start an agent](../guides/powershell.md#start-an-agent), [Answer a key with a scriptblock](../guides/powershell.md#answer-a-key-with-a-scriptblock),
   [Start a proxy](../guides/powershell.md#start-a-proxy), and [Read a connector stream](../guides/powershell.md#read-a-connector-stream).
2. The agent module in one page: [about_Community.Zabbix.Agent](../../src/Zabbix.PowerShell.Agent/en-US/about_Community.Zabbix.Agent.help.txt).
3. The PowerShell sections of the guides: [Agents](../guides/zabbix-agents.md#use-them-from-powershell),
   [Items](../guides/items.md#answer-keys-from-powershell), [Plugins](../guides/plugins.md#load-plugins-from-powershell),
   [Proxies](../guides/proxies.md#use-it-from-powershell), and [Listeners](../guides/listeners.md#use-it-from-powershell).
   Each guide's other sections show the same in C#, and you don't need them.
4. The command references for [Community.Zabbix.Agent](../reference/Community.Zabbix.Agent/README.md) and
   [Community.Zabbix.Proxy](../reference/Community.Zabbix.Proxy/README.md).

### Try it

**Exercise 4.1: Answer a key from a scriptblock.** Start a passive agent on port 30150, answer `app.health` with `ok`, test the key
without a server, and read it as the server would.

<details>
<summary>Solution</summary>

```powershell
Import-Module Community.Zabbix.Agent
Start-ZbxPassiveAgent -Name lab-agent -HostName lab-web-01 -AllowedPeer '127.0.0.1' -Port 30150
Register-ZbxAgentHandler -Session lab-agent -KeyName 'app.health' -ScriptBlock { 'ok' }
Test-ZbxAgentItem 'app.health' -Session lab-agent
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'app.health', 'agent.version'
Stop-ZbxPassiveAgent -Name lab-agent
```

A passive agent answers only the addresses in `-AllowedPeer`. A scriptblock runs in the session's own runspace, so it sees none of
your variables.

</details>

**Exercise 4.2: Answer an active check.** On the server, give *lab-db-01* an active check for `app.version`. Then start an active
agent for it that answers `2.4.1` from the first check, and see the value arrive.

<details>
<summary>Solution</summary>

```powershell
# Configuration, on the server: the item that asks for the key
Get-ZbxHost -Name 'lab-db-01' |
    New-ZbxItem -Name 'App version' -Key 'app.version' -Type ZabbixActive -ValueType Character -Delay 1m

# The agent: it answers the key
$handler = New-ZbxAgentHandler -KeyName 'app.version' -ScriptBlock { '2.4.1' }
Start-ZbxActiveAgent -Name lab-active -HostName 'lab-db-01' -Server 'localhost:10051' -Handler $handler
Start-Sleep -Seconds 90                            # the server's next configuration refresh, and the first check

Get-ZbxItem -Host 'lab-db-01' -Key 'app.version' | Format-Table Key, LastValue
(Get-ZbxActiveAgent -Name lab-active).AgentStatus | Format-Table DeliveredCount, RejectedCount
Stop-ZbxActiveAgent -Name lab-active
```

The item is configuration: you create it, or a template you link brings it, and the agent only answers it. A handler given to
`-Handler` answers from the first check. One registered after the start answers from then on, and a check that runs before it is
sent as not supported.

</details>

**Exercise 4.3: Run a proxy from a script.** Follow the [PowerShellProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/PowerShellProxy)
sample. Its `-Setup` step is configuration: it creates the proxy and what it monitors with `Community.Zabbix` commands. Its
`-Server` step starts the active proxy session that checks the web sites.

### Check yourself

- You can choose between an active and a passive agent for a given firewall.
- You can say which part is configuration, the items and templates on the server, and which is the agent's: answering keys.
- You know where a handler runs, and what it can't see.
- You know how to start an agent so that a key answers from the server's first check.
- You can find, read the log of, and stop each session you started.

## Level 5: Automate in production

**Stage:** Advanced. **Before it:** level 4.

### What you'll learn

- Keep configuration in files: export it, check a file, compare it with the server, and import it.
- Run unattended, with a token from a secret store, retries, and errors that end the script.
- Work with several servers, and in parallel, passing a connection to each runspace.
- Call any API method that has no command of its own.
- Export logs, traces, and metrics, and find out what went wrong.

### Read

1. The help for [Export-ZbxConfiguration](../reference/Community.Zabbix/Export-ZbxConfiguration.md),
   [Test-ZbxConfiguration](../reference/Community.Zabbix/Test-ZbxConfiguration.md),
   [Compare-ZbxConfiguration](../reference/Community.Zabbix/Compare-ZbxConfiguration.md), and
   [Import-ZbxConfiguration](../reference/Community.Zabbix/Import-ZbxConfiguration.md).
2. [Connect to a server](../guides/powershell.md#connect-to-a-server) again, for connections in jobs and parallel runspaces, and
   [Retry a failed call](../guides/powershell.md#retry-a-failed-call).
3. The help for [Invoke-ZbxApi](../reference/Community.Zabbix/Invoke-ZbxApi.md) and [Get-ZbxError](../reference/Community.Zabbix/Get-ZbxError.md).
4. The PowerShell section of [Telemetry](../guides/telemetry.md#use-it-from-powershell).
5. [Troubleshooting: The PowerShell modules](../TROUBLESHOOTING.md#the-powershell-modules) and [Known limitations: PowerShell](../KNOWN-LIMITATIONS.md#powershell).

### Try it

**Exercise 5.1: Keep a template in a file, and catch drift.** Create a template, export it to a file, change it by hand, and find the
change. Then put the file's version back.

<details>
<summary>Solution</summary>

```powershell
New-ZbxTemplate -Name 'Lab app' -Group 'Templates' -Description 'Kept in lab-app.yaml'
Export-ZbxConfiguration -Template 'Lab app' -Path ./lab-app.yaml
Test-ZbxConfiguration ./lab-app.yaml

Set-ZbxTemplate -Name 'Lab app' -Description 'changed by hand'
$rules = @{ Templates = @{ UpdateExisting = $true } }
$drift = Compare-ZbxConfiguration -Path ./lab-app.yaml -Rules $rules
$drift.templates.updated | ForEach-Object { '{0}: "{1}" on the server, "{2}" in the file' -f $_.before.template, $_.before.description, $_.after.description }

Import-ZbxConfiguration -Path ./lab-app.yaml -Rules $rules -WhatIf
Import-ZbxConfiguration -Path ./lab-app.yaml -Rules $rules
```

The file's extension names its format. An empty comparison means the server matches the file for the kinds of object the rules
cover. Keep such files in source control, and review a change as a diff before you import it. `Export-ZbxConfiguration` redacts
passwords and SNMP communities, and `Import-ZbxConfiguration` refuses a file that holds a redacted one rather than write
`***REDACTED***` over the real secret: export with `-Unredacted`, and keep that file safe, when it must put secrets back.

</details>

**Exercise 5.2: Count items in parallel.** Count the items of every lab host, four hosts at a time. Start from a new shell, or run
`Disconnect-ZbxServer` first, so the connection you keep is the one you pass in.

<details>
<summary>Solution</summary>

```powershell
$zbx = Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken $token -Trapper localhost:10051 -PassThru
Get-ZbxHost -Name 'lab-*' | ForEach-Object -Parallel {
    [pscustomobject]@{ Host = $_.HostName; Items = Get-ZbxItem -Host $_ -CountOutput -Connection $using:zbx }
} -ThrottleLimit 4
```

Each parallel runspace starts unconnected. Pass the connection in with `$using:` rather than connecting again in each one.

</details>

**Exercise 5.3: Make a script safe to schedule.** Write a script that connects with a token from a secret store, retries what can be
retried, stops at the first error with a clear exit code, and always disconnects.

<details>
<summary>Solution</summary>

```powershell
$ErrorActionPreference = 'Stop'
$token = Get-Secret -Name ZabbixApiToken           # Microsoft.PowerShell.SecretManagement returns a SecureString
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -MaximumRetryCount 3 -RetryIntervalSec 5
try {
    Get-ZbxHost -Group 'Lab' | Set-ZbxHost -Description "Checked $(Get-Date -Format u)"
}
catch {
    Write-Error "$($_.FullyQualifiedErrorId): $($_.Exception.Message)" -ErrorAction Continue
    exit 1
}
finally {
    Disconnect-ZbxServer
}
```

A failed API call is a non-terminating error, so `$ErrorActionPreference = 'Stop'` makes it end the script. `-MaximumRetryCount` sends a
read again after a failure a retry can help, and a change only when it never reached the server.

</details>

### Check yourself

- Your configuration lives in files you can review, and you can tell when the server has drifted from them.
- Your scheduled scripts hold no secret, and fail with an exit code a scheduler sees.
- You can call any API method, with or without a command for it.
- You can turn on the module's logging, or export it, when something goes wrong.

## Go further

- The command references: [Community.Zabbix](../reference/Community.Zabbix/README.md),
  [Community.Zabbix.Agent](../reference/Community.Zabbix.Agent/README.md), and
  [Community.Zabbix.Proxy](../reference/Community.Zabbix.Proxy/README.md).
- [Features: PowerShell modules](../FEATURES.md#powershell-modules): everything the three modules do.
- [The .NET path](dotnet.md): to write item providers, plugins, and proxies in C#, which a session can load.
- [The PowerShell module contract](../design/powershell-module.md): how the modules are built on the SDK, for contributors.
