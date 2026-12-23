<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 6. Agents

**The PowerShell path** · Chapter 6 of 8 · Before this: [5. Send, read and watch values](05-values.md)

## Why it's included

Some checks are easiest to write as a few lines of PowerShell: a service's state, a file count, a value from a REST
call. Zabbix's own agent can only run them as external scripts, one process per check. The `Community.Zabbix.Agent`
module runs a Zabbix agent inside your PowerShell session, and answers item keys from scriptblocks you register. It is
the SDK's agent, so it speaks the real protocol, retries, buffers through outages and answers Zabbix's own keys as well.

## What it can do

| Task | Where |
| --- | --- |
| Start an active or passive agent as a session | [Agent sessions](#agent-sessions), [Start an agent](#start-an-agent) |
| Carry the settings of a `zabbix_agentd.conf` over, and name several servers | [Coming from zabbix_agentd.conf](#coming-from-zabbix_agentdconf), [Several servers](#several-servers) |
| Answer keys with scriptblocks, from the first check | [Answer a key with a scriptblock](#answer-a-key-with-a-scriptblock), [How a scriptblock answers](#how-a-scriptblock-answers) |
| Hand a handler data, and limit the keys a session answers | [Hand a handler data](#hand-a-handler-data), [Limit the keys](#limit-the-keys) |
| Create the host and its items for the keys a session answers | [Provision the host](#provision-the-host) |
| Load C# plugins into a session | [Load plugins](#load-plugins) |
| Read what a session delivered, and why values don't arrive | [Read a session's status](#read-a-sessions-status), [Read a session's log](#read-a-sessions-log) |
| Find the page for every other command and parameter | [More in the reference](#more-in-the-reference) |

## Start here

The chapter needs PowerShell and the `Community.Zabbix.Agent` module, which imports `Community.Zabbix` itself. The samples that
create objects or send to a server also need a connection, as in [chapter 1](01-quickstart.md#1-connect). On the
[lab server](../start/lab.md) the addresses are `http://localhost:8080/` and `localhost:10051`, where the samples say
`https://zabbix.example/` and `zabbix.example:10051`.

```powershell
Import-Module Community.Zabbix.Agent
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -Trapper zabbix.example:10051
```

A passive agent is polled by the server, so the server must reach the machine the session runs on. The lab's server runs in a
container: it reaches a session on your machine at the gateway address of the lab's Docker network, and connects from that
network. [Let the server reach your machine](../start/lab.md#let-the-server-reach-your-machine) has the command that prints both,
and what to use in a codespace or with Docker Desktop. The samples that the server polls write them as `172.18.0.1` and
`172.18.0.0/16`: use your own two values there. A session's log names each peer it refuses
([Read a session's log](#read-a-sessions-log)).

## Agent sessions

A `Start-` command of the Agent module, or of the Proxy module in [chapter 7](07-proxies.md), starts a session that keeps
running after it returns, in the background of the runspace, under its `-Name`. The other commands find it by that name: as
`-Name` when the session is what they act on (`Stop-`, `Get-`), and as `-Session` when they act on something in it (`Register-`,
`Initialize-ZbxAgentHost`). Both also take the session object that `Get-` or `-PassThru` writes, from the pipeline too
(`Get-ZbxPassiveAgent web-agent | Register-ZbxAgentHandler -KeyName app.health -ScriptBlock { 'ok' }`), and Tab offers the names
of the running sessions of the kind. A handler is registered under a key's name, `-KeyName`, without parameters: it answers the
key with any parameters.

```powershell
Start-ZbxPassiveAgent -Name web-agent -HostName web-02 -AllowedPeer '127.0.0.1', '172.18.0.0/16' -Port 30150
Register-ZbxAgentHandler -Session web-agent -KeyName 'app.queue' -ScriptBlock { param($key) "depth of $($key.Parameters[0])" }
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'app.queue[orders]', 'agent.version'
```

```text
Key               Value           IsSupported Error
---               -----           ----------- -----
app.queue[orders] depth of orders True
agent.version     7.4.0           True
```

- `Get-ZbxActiveAgent` and `Get-ZbxPassiveAgent` list the sessions, every one or those a name or a wildcard selects
  (`Get-ZbxPassiveAgent web-*`).
- `Stop-ZbxActiveAgent` and `Stop-ZbxPassiveAgent` end a session, as `Remove-Module` and a closing runspace do.
- A session lives in the PowerShell process that started it. When a script ends and its `pwsh` process exits, its sessions stop
  with it. [Keep a session running](08-automation.md#keep-a-session-running) shows the script that a service or a container
  runs.
- A session's warnings wait while no command runs. The next command that calls a server or a session, such as `Get-ZbxHost` or
  `Test-ZbxAgentItem`, writes them. The session's log has them at any time ([Read a session's log](#read-a-sessions-log)).
- The module's concepts are also a help topic in the shell: `Get-Help about_Community.Zabbix.Agent`.

### Start an agent

- `Start-ZbxActiveAgent` asks the server for its host's active checks and pushes their values. It needs no open port.
- `Start-ZbxPassiveAgent` listens on `-Port` (10050) and answers only `-AllowedPeer`, which it requires, as Zabbix's own agent
  requires `Server=`.
- Both answer `agent.ping`, `agent.version`, `agent.hostname`, and `system.uname`, and the [bundled
  keys](../reference/bundled-items.md) unless you pass `-NoBundledItems`.
- Both load [plugins](#load-plugins): `-Plugin` names them, `-PluginPath` is their folder, and `-PluginSetting` is each one's
  settings. A plugin that can't be loaded fails the start.

### Coming from zabbix_agentd.conf

`-Path` reads the file as Zabbix's agent does, on either command. A parameter given beside it wins over the file's
setting, so an agent can take another port or refresh interval than the one installed on the host:

```text
Start-ZbxActiveAgent -Name 'web' -Path /etc/zabbix/zabbix_agentd.conf -RefreshInterval '30s'
Start-ZbxPassiveAgent -Name 'web-listener' -Path /etc/zabbix/zabbix_agentd.conf -Port 30150
```

`-KeyRule` replaces the file's whole list of rules, and any TLS parameter replaces all of the file's TLS settings. A line
the SDK can't carry out is refused, with its line number. Without a file, each setting is a parameter, and its help names
the Zabbix setting it stands for:

| `zabbix_agentd.conf` | Parameter | On |
| --- | --- | --- |
| `Hostname` | `-HostName` | Both |
| `ServerActive` | `-Server` | `Start-ZbxActiveAgent` |
| `HostMetadata` | `-HostMetadata` | `Start-ZbxActiveAgent` |
| `RefreshActiveChecks` | `-RefreshInterval` | `Start-ZbxActiveAgent` |
| `HeartbeatFrequency` | `-HeartbeatInterval` | `Start-ZbxActiveAgent` |
| `TLSConnect` | `-Tls` | `Start-ZbxActiveAgent` |
| `Server` | `-AllowedPeer` | `Start-ZbxPassiveAgent` |
| `ListenIP`, `ListenPort` | `-Address`, `-Port` | `Start-ZbxPassiveAgent` |
| `Timeout` | `-CheckTimeout` | `Start-ZbxPassiveAgent` |
| `TLSAccept` | `-TlsAccept` | `Start-ZbxPassiveAgent` |
| `AllowKey`, `DenyKey` | `-KeyRule` | Both |
| `TLSPSKIdentity`, `TLSPSKFile` | `-PskIdentity`, `-Psk` | Both |
| `TLSCertFile`, `TLSKeyFile`, `TLSCAFile`, `TLSCRLFile` | `-Certificate`, `-CertificateKey`, `-CertificateAuthority`, `-CertificateRevocationList` | Both |
| `TLSServerCertIssuer`, `TLSServerCertSubject` | `-ServerIssuer`, `-ServerSubject` | Both |
| `UserParameter` | `Register-ZbxAgentHandler`, or `-Handler` | Both |

[Encrypt the Zabbix protocol](08-automation.md#encrypt-the-zabbix-protocol) has the TLS parameters, with a walk-through.

### Several servers

`-Server` on `Start-ZbxActiveAgent` takes what `ServerActive` takes, and PowerShell's own list adds a third spelling:

| You write | It means |
| --- | --- |
| `-Server zbx1, zbx2` (a PowerShell list) | The nodes of one HA cluster. The agent sends to the active node and fails over. |
| `-Server 'zbx1;zbx2'` (one string, `;`) | The same HA cluster, as `ServerActive` spells it. Quote it: a bare `;` ends the command. |
| `-Server 'zbx-a,zbx-b'` (one string, `,`) | Two independent destinations. Each gets every value. |

The comma inside the quotes and the comma of a list mean different things, so check what you started. Each destination has a row
in the session's `DestinationStatus`:

```powershell
Start-ZbxActiveAgent -Name ha -HostName web-01 -Server 'zbx-a.example:10051,zbx-b.example:10051' -NoWait
(Get-ZbxActiveAgent -Name ha).DestinationStatus | Format-Table Name, DeliveredCount, LastRefusal
Stop-ZbxActiveAgent -Name ha
```

Against the lab, with `localhost:10051,127.0.0.1:10051` as the two destinations and a host the server doesn't have:

```text
Name                DeliveredCount LastRefusal
----                -------------- -----------
ha[localhost:10051]              0 host [web-01] not found
ha[127.0.0.1:10051]              0 host [web-01] not found
```

Every other `-Server` of the modules (`Send-ZbxData`, `Start-ZbxActiveProxy`) names one server, and a list there is its HA nodes.

### Keep unsent values through a restart

An active agent retries until the server takes a value, and keeps what waits in memory. When the session ends while the server is away,
those values are lost. `-BufferMode Hybrid` moves them to files under `-BufferPath` when memory fills and when the session
stops, and `-BufferMode Disk` writes every value to the files before it's sent. The next session with the same `-Name` and `-Server` sends
them before anything new:

```powershell
Start-ZbxActiveAgent -Name 'web-agent' -HostName 'web-01' -Server 'zabbix.example' -BufferMode Hybrid -BufferPath '/var/lib/zabbix-agent'
```

A hybrid buffer takes 16 MB of memory before it moves to disk. `-MemoryBufferSize` and `-MemoryBufferAge` change that.
A quiet agent may not fill it for days, and a killed process loses what memory held: `-MemoryBufferAge '10m'` moves values to the
files once one has waited 10 minutes, and `Disk` risks none.
To start the next session while the server is still away, add `-NoWait`: without it the command waits for the server's item list, and
stops the session when none comes. Such a session collects nothing new until the server has sent its item list, so leave a running
session running through an outage.

### Answer a key with a scriptblock

`Register-ZbxAgentHandler` adds a scriptblock for a key on an active or a passive agent, and `Unregister-ZbxAgentHandler`
removes it. `Test-ZbxAgentItem` answers a key without a server.

- The first argument is the parsed key, and what the scriptblock writes, as text, is the value: one line for each object.
- A handler that throws makes the key not supported until it answers again.
- A handler registered after the start answers from then on, and a check that runs before it is sent as not supported. To answer
  from the first check, give the `Start-` command the handlers as `-Handler`, which takes `New-ZbxAgentHandler`'s bindings.
- A handler runs in the session's own runspace, with `Community.Zabbix` and the agent module imported, but not your variables,
  functions, or connections. `$script:` variables persist between calls, and a session's handlers run one at a time. A slow one
  holds up the others, so run a slow check in a session of its own.
- The scriptblocks go into the same table of keys that the session's built-in keys and its plugins' keys are in. Each replaces a
  plugin's key or a built-in key of the same name, which answers again once the scriptblock is unregistered.
- `Get-ZbxAgentItem -Key` takes several keys. `Test-ZbxAgentItem -Key` takes one: pipe several to it
  (`'app.health', 'agent.ping' | Test-ZbxAgentItem -Session web-agent`).

### Hand a handler data

A handler sees none of your variables, so what it needs from your script goes in with `-ArgumentList`. The values arrive after the
key, as data, and never become part of the handler's code:

```powershell
$spool = '/var/spool/app'
Register-ZbxAgentHandler -Session web-agent -KeyName app.files -ArgumentList $spool -ScriptBlock {
    param($key, $folder)
    @(Get-ChildItem -LiteralPath $folder -Filter $key.Parameters[0]).Count
}
Test-ZbxAgentItem 'app.files[*.log]' -Session web-agent
```

```text
Key              Value IsSupported Error
---              ----- ----------- -----
app.files[*.log] 4     True
```

`New-ZbxAgentHandler` takes `-ArgumentList` the same way. Inside a handler, `$spool` itself is empty.

A handler can also read a variable of yours as `$using:spool`, as a `ForEach-Object -Parallel` scriptblock does. The value is read
once, in your scope, when the handler is registered, so a later change to `$spool` doesn't reach the handler, and a variable that
isn't set is an error at registration:

```powershell
Register-ZbxAgentHandler -Session web-agent -KeyName app.files.count -ScriptBlock {
    @(Get-ChildItem -LiteralPath $using:spool).Count
}
```

Use `-ArgumentList` for values that differ between handlers sharing one scriptblock, and `$using:` for the rest.

### Limit the keys

Without `-KeyRule`, a session answers every key it has but `system.run`, as Zabbix's agents do. `-KeyRule` takes the lines of an
agent's configuration, tried in order, and the first that matches decides. A pattern without brackets matches only a key without
parameters, as in Zabbix, so a key that is asked both ways needs both lines:

```powershell
Stop-ZbxPassiveAgent -Name web-agent
Start-ZbxPassiveAgent -Name web-agent -HostName web-02 -AllowedPeer '127.0.0.1' -Port 30150 `
    -KeyRule 'AllowKey=app.*', 'AllowKey=app.*[*]', 'AllowKey=agent.*', 'DenyKey=*' `
    -Handler (New-ZbxAgentHandler -KeyName app.health -ScriptBlock { 'ok' })
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'app.health', 'agent.ping', 'system.uname'
```

```text
Key          Value IsSupported Error
---          ----- ----------- -----
app.health   ok    True
agent.ping   1     True
system.uname       False       This agent does not answer the key.
```

`-NoBundledItems` leaves Zabbix's own keys for the machine (`vfs.fs.size`, `proc.num`, and the rest) out altogether.

### Provision the host

`Initialize-ZbxAgentHost` creates or reuses the host, its interface, and one item per key the session answers of its own: its
built-in keys, its plugins' keys and its scriptblock handlers' keys, not the bundled Zabbix keys, which a template asks for.
`Publish-ZbxAgentHost` adds items for later handlers. `Unpublish-ZbxAgentHost` deletes only what the session created; with
`-Stale`, only the items of keys the session no longer answers, asking for each.

The commands use the connection, and create the host group when it's missing. For a passive session, `-InterfaceAddress` and
`-InterfacePort` are where the server polls the session, and the session must admit the server in `-AllowedPeer`. On the lab,
those are the gateway address and the network from [Start here](#start-here):

```powershell
Stop-ZbxPassiveAgent -Name web-agent
Start-ZbxPassiveAgent -Name web-agent -HostName web-02 -AllowedPeer '127.0.0.1', '172.18.0.0/16' -Port 30150 `
    -Handler (New-ZbxAgentHandler -KeyName app.health -ScriptBlock { 'ok' })
Initialize-ZbxAgentHost -Session web-agent -HostGroup 'Web servers' -InterfaceAddress '172.18.0.1' -InterfacePort 30150
(Get-ZbxAgentHost -Session web-agent).Items
Start-Sleep -Seconds 60                            # the server's next configuration refresh, and its first polls
Get-ZbxItem -Host web-02 | Sort-Object Key | Format-Table Key, LastValue
```

```text
Key            HasLocalHandler
---            ---------------
agent.hostname True
app.health     True
system.uname   True
agent.ping     True
agent.version  True

Key            LastValue
---            ---------
agent.hostname web-02
agent.ping     1
agent.version  7.4.0
app.health     ok
system.uname   Linux vm 6.18.44 #1 SMP PREEMPT_DYNAMIC x86_64
```

- An item is created for a handler's key name, without parameters. A handler that reads a parameter, such as `app.queue` above,
  needs an item whose key carries it. Create that item yourself, with the type the session's items have (`Zabbix` for a passive
  session, `ZabbixActive` for an active one):
  `Get-ZbxHost -Name web-02 | New-ZbxItem -Name 'Orders queue' -Key 'app.queue[orders]' -Type Zabbix -ValueType Text -Delay 1m`.
- Every key but the built-in ones gets `-ValueType`, `Text` unless you give it. Give `Unsigned` or `Float` for numbers you want
  to graph.
- `Initialize-ZbxAgentHost -HostName web-03 -Key 'app.health', 'app.version' -HostGroup 'Web servers'` provisions a host for keys
  you name, with no session, as for an agent that runs on another machine. Its items are active checks.

## How a scriptblock answers

A session of the `Community.Zabbix.Agent` module is the SDK's agent, with the module's logging, clock, and meters.
`Register-ZbxAgentHandler` turns a scriptblock into a handler and adds it to the agent's table of keys, so a scriptblock is
answered exactly as a built-in key is, from the next check on:

```powershell
Import-Module Community.Zabbix.Agent
Start-ZbxPassiveAgent -Name web -HostName web-01 -AllowedPeer '127.0.0.1', '10.0.0.0/24' -Port 30151
Register-ZbxAgentHandler -Session web -KeyName app.health -ScriptBlock { 'ok' }
Register-ZbxAgentHandler -Session web -KeyName app.queue.depth -ScriptBlock { param($key) @(Get-ChildItem "/var/spool/app/$($key[0])").Count }
Test-ZbxAgentItem 'app.queue.depth[orders]' -Session web                 # as the agent answers it, without a server
Stop-ZbxPassiveAgent -Name web
```

- **Its key and value.** A scriptblock's first argument is the parsed `ZabbixItemKey`, and what it writes, as text, is the value: one line
  for each object, so a scriptblock that answers one value writes one object.
  A scriptblock that throws answers not supported with its message until it answers again.
- **Where it runs.** In the session's own runspace, with `Community.Zabbix` and the agent module imported, but not your variables,
  functions, or connections. A scriptblock that calls the API must connect itself. Each call runs in a scope of its own, so a
  variable a scriptblock means to keep between calls is a `$script:` one. A session's scriptblocks run one at a time.
- **Several keys as a unit.** `New-ZbxAgentHandler` builds a key name and scriptblock binding. A script that writes several is a set of
  keys, piped into one session or several: `.\QueueKeys.ps1 | Register-ZbxAgentHandler -Session web`.
- **C# providers in a session.** `-Plugin`, `-PluginPath`, and `-PluginSetting` on `Start-ZbxActiveAgent` and
  `Start-ZbxPassiveAgent` load plugins ([Load plugins](#load-plugins)). A scriptblock registered under a plugin's key replaces
  it.

## Load plugins

A plugin is a .NET library of item keys, written in C# ([8. Custom items](../sdk/08-custom-items.md#load-keys-from-plugins) in the .NET
path). You don't need C# to load one that someone built for you. `-Plugin`, `-PluginPath`, and `-PluginSetting` on
`Start-ZbxActiveAgent` and `Start-ZbxPassiveAgent` load plugins:

```powershell
Start-ZbxActiveAgent -Name web -HostName web-01 -Server zabbix.example:10051 -Plugin Queues -PluginPath /opt/zabbix-dotnet/plugins `
    -PluginSetting @{ Queues = @{ ConnectionString = 'Server=mq-01' } }
```

- A plugin is its project's `dotnet publish` output, in a folder named after it under `-PluginPath`. For the sample above, the
  session loads `/opt/zabbix-dotnet/plugins/Queues/Queues.dll`. The
  [ItemPlugin](https://github.com/schroeder247/community-zabbix/tree/main/samples/ItemPlugin) sample is a plugin to try, and its
  README has the command that publishes it into such a folder.
- `-Plugin` needs `-PluginPath`, and only the plugins `-Plugin` names are loaded.
- A plugin that can't load fails the start, and the error names the file it looked for.
- A scriptblock registered under a plugin's key replaces it.

## Read a session's status

An active session's `AgentStatus` holds what it has delivered and what the server refused. This sample needs a host *web-01* on
the server with an active check for `app.health`, which [exercise 6.2](#try-it) shows how to create:

```powershell
$handler = New-ZbxAgentHandler -KeyName 'app.health' -ScriptBlock { 'ok' }
Start-ZbxActiveAgent -Name 'web-active' -HostName 'web-01' -Server 'zabbix.example:10051' -Handler $handler
Start-Sleep -Seconds 90
(Get-ZbxActiveAgent -Name 'web-active').AgentStatus | Format-List DeliveredCount, RejectedCount, Stored, Held, LastDelivered, LastRefusal, Fault
Stop-ZbxActiveAgent -Name 'web-active'
```

```text
DeliveredCount : 4
RejectedCount  : 0
Stored         : 0
Held           : 0
LastDelivered  : 12/21/2026 22:11:56 +00:00
LastRefusal    :
Fault          :
```

- `DeliveredCount` is the values the server took. It leaves out the ones the server acknowledged and did not take, such as a
  value for an item it doesn't know: those are in `FailedCount`. `RejectedCount` is the values refused for good. `Stored` values wait to be sent,
  and `Held` ones were sent and are kept for another try, after a failed delivery or while the server pauses. `Fault` holds the
  error of a loop that is failing now.
- `Start-ZbxActiveAgent` waits up to `-Timeout` (30 s) for the server's first answer. A server that doesn't answer in time ends the
  command with an error and stops the session, so a wrong address fails at once and not silently. `-NoWait` returns at once.
- A server that answers with a refusal doesn't end the command. It writes a warning with the server's reason, and the session
  keeps asking:

  ```text
  WARNING: the server's first answer, from 'zabbix.example:10051' for host 'web-01', was a refusal: host [web-01] not found. The
  agent keeps asking; if the host doesn't exist yet, Initialize-ZbxAgentHost -Session 'web-active' creates it with the agent's items.
  ```

  The server refuses a host it doesn't have, and a host you created a moment ago, until its next configuration refresh, 10
  seconds later by default. The warnings stop by themselves then.
- `LastRefusal` holds the server's latest reason in its own words. The session's log masks them, as the next section says.
- A passive session has no `AgentStatus`: the server asks, and nothing is stored. Its `Listener` shows the addresses it listens on.

## Read a session's log

A session runs in the background, so its log is where to see why values don't arrive. `Get-ZbxActiveAgentLog` and
`Get-ZbxPassiveAgentLog` read the entries a session keeps, and `Clear-ZbxActiveAgentLog` and `Clear-ZbxPassiveAgentLog` empty
them. Each takes one session, by `-Name`, which is required. The log holds every level, down to each connection, so name the
level you want:

```powershell
Get-ZbxPassiveAgentLog -Name web-agent -Level Information -Tail 20 | Format-List Timestamp, Level, Message
```

```text
Timestamp : 12/21/2026 22:05:21 +00:00
Level     : Information
Message   : Listening on 0.0.0.0:30150, accepting Unencrypted, peers 127.0.0.1, 172.18.0.0/16
```

- `-Level Warning` shows refusals and failed handlers, such as `Connection from 172.18.0.3 refused: peer_not_allowed` for a server
  that `-AllowedPeer` doesn't admit. `-Tail` takes the latest entries.
- Without `-NonInteractive`, a log command with no `-Name` prompts for it, which hangs a script that nobody watches
  ([Run a script from a scheduler](08-automation.md#run-a-script-from-a-scheduler)).
- A log entry shows a server's own words as `[redacted]`, because a server repeats parts of the request in them:
  `Active agent web-active: the server refused the active checks request: [redacted]`. The words themselves are in the warning the
  `Start-` command wrote and in `AgentStatus.LastRefusal`.

## More in the reference

The chapter doesn't show every parameter. Each command's page in the
[Community.Zabbix.Agent reference](../reference/Community.Zabbix.Agent/README.md), which lists the commands by task, has all of
them, with examples that `Get-Help <command> -Examples` shows in the shell too. `Get-Help about_Community.Zabbix_Examples` says
what the examples need before they run:

| You want to | Command and parameter |
| --- | --- |
| Register the host by auto-registration, with metadata an action filters on | [`Start-ZbxActiveAgent -HostMetadata`](../reference/Community.Zabbix.Agent/Start-ZbxActiveAgent.md) |
| Ask for the active checks more often, or send heartbeats | [`Start-ZbxActiveAgent -RefreshInterval`, `-HeartbeatInterval`](../reference/Community.Zabbix.Agent/Start-ZbxActiveAgent.md) |
| Wait longer for the server's first answer, or not at all | [`Start-ZbxActiveAgent -Timeout`, `-NoWait`](../reference/Community.Zabbix.Agent/Start-ZbxActiveAgent.md) |
| Listen on one address, and bound a check's time | [`Start-ZbxPassiveAgent -Address`, `-CheckTimeout`](../reference/Community.Zabbix.Agent/Start-ZbxPassiveAgent.md) |
| Encrypt a session, and choose what a listener accepts | [`-Tls`, `-TlsAccept`, `-PskIdentity`, `-Psk`, and the certificate parameters](../reference/Community.Zabbix.Agent/Start-ZbxPassiveAgent.md), [chapter 8](08-automation.md#encrypt-the-zabbix-protocol) |
| Get the session object from a `Start-` or `Register-` command | `-PassThru` on [`Start-ZbxActiveAgent`](../reference/Community.Zabbix.Agent/Start-ZbxActiveAgent.md), [`Start-ZbxPassiveAgent`](../reference/Community.Zabbix.Agent/Start-ZbxPassiveAgent.md), [`Register-ZbxAgentHandler`](../reference/Community.Zabbix.Agent/Register-ZbxAgentHandler.md) |
| Build handlers once and give them to several sessions | [`New-ZbxAgentHandler`](../reference/Community.Zabbix.Agent/New-ZbxAgentHandler.md), [`Register-ZbxAgentHandler -Binding`](../reference/Community.Zabbix.Agent/Register-ZbxAgentHandler.md) |
| Remove a handler without the confirmation prompt | [`Unregister-ZbxAgentHandler -Force`](../reference/Community.Zabbix.Agent/Unregister-ZbxAgentHandler.md) |
| Choose what `agent.hostname` answers in a test, get the bare value, or bound a handler's time | [`Test-ZbxAgentItem -HostName`, `-Raw`, `-Timeout`](../reference/Community.Zabbix.Agent/Test-ZbxAgentItem.md) |
| Provision a host with no session, and choose the items' value type | [`Initialize-ZbxAgentHost -Key`, `-HostName`, `-ValueType`](../reference/Community.Zabbix.Agent/Initialize-ZbxAgentHost.md) |
| Add items for handlers registered later | [`Publish-ZbxAgentHost`](../reference/Community.Zabbix.Agent/Publish-ZbxAgentHost.md) |
| Read the provisioned host back, with each item's handler | [`Get-ZbxAgentHost`](../reference/Community.Zabbix.Agent/Get-ZbxAgentHost.md) |
| Export the provisioned host as YAML, JSON or XML | [`Export-ZbxAgentHost`](../reference/Community.Zabbix.Agent/Export-ZbxAgentHost.md) |
| Delete what a session created, or only its stale items | [`Unpublish-ZbxAgentHost`, `-Stale`, `-Force`](../reference/Community.Zabbix.Agent/Unpublish-ZbxAgentHost.md) |
| List, stop, and read the log of a session | [`Get-ZbxActiveAgent`](../reference/Community.Zabbix.Agent/Get-ZbxActiveAgent.md), [`Get-ZbxPassiveAgent`](../reference/Community.Zabbix.Agent/Get-ZbxPassiveAgent.md), [`Stop-ZbxActiveAgent`](../reference/Community.Zabbix.Agent/Stop-ZbxActiveAgent.md), [`Stop-ZbxPassiveAgent`](../reference/Community.Zabbix.Agent/Stop-ZbxPassiveAgent.md), [`Get-ZbxActiveAgentLog`](../reference/Community.Zabbix.Agent/Get-ZbxActiveAgentLog.md), [`Get-ZbxPassiveAgentLog`](../reference/Community.Zabbix.Agent/Get-ZbxPassiveAgentLog.md), [`Clear-ZbxActiveAgentLog`](../reference/Community.Zabbix.Agent/Clear-ZbxActiveAgentLog.md), [`Clear-ZbxPassiveAgentLog`](../reference/Community.Zabbix.Agent/Clear-ZbxPassiveAgentLog.md) |

## Try it

**Exercise 6.1: Answer a key from a scriptblock.** Start a passive agent on port 30150, answer `app.health` with `ok`, test the key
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

**Exercise 6.2: Answer an active check.** On the server, give *lab-db-01* an active check for `app.version`. Then start an active
agent for it that answers `2.4.1` from the first check, and see the value arrive. The host is one of the three that
[exercise 3.1](03-manage-objects.md#try-it) creates, and the solution needs a connection.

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

```text
Key         LastValue
---         ---------
app.version 2.4.1
```

`DeliveredCount` counts the values the server has taken by then.

The item is configuration: you create it, or a template you link brings it, and the agent only answers it. A handler given to
`-Handler` answers from the first check. One registered after the start answers from then on, and a check that runs before it is
sent as not supported. The server gives the agent the new item only after its next configuration refresh, which is why the
solution waits.

</details>

## Clean up

The samples of this chapter created a host group, and hosts in it. `Unpublish-ZbxAgentHost` deletes what a session created, and
the other commands delete the rest:

```powershell
Unpublish-ZbxAgentHost -Session web-agent -Confirm:$false
Stop-ZbxPassiveAgent -Name web-agent
Get-ZbxHost -Name 'web-0*' | Remove-ZbxHost -Confirm:$false
Remove-ZbxHostGroup -Name 'Web servers' -Confirm:$false
```

Chapters 7 and 8 use the exercises' *Lab* group and hosts, so keep those.

## Check yourself

- You can choose between an active and a passive agent for a given firewall.
- You can say which part is configuration (the items and templates on the server) and which is the agent's: answering keys.
- You know where a handler runs, and what it can't see.
- You know how to start an agent so that a key answers from the server's first check.
- You can read a session's status and its log, and say where the server's reason for a refusal is shown.

## Next

[7. Proxies and connectors](07-proxies.md): run a proxy from a script, and read a connector's stream.
