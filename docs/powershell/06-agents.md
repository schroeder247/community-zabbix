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
| Answer keys with scriptblocks, from the first check | [Answer a key with a scriptblock](#answer-a-key-with-a-scriptblock), [How a scriptblock answers](#how-a-scriptblock-answers) |
| Create the host and its items for the keys a session answers | [Provision the host](#provision-the-host) |
| Load C# plugins into a session | [Load plugins](#load-plugins) |
| Read what a session delivered | [Read a session's status](#read-a-sessions-status) |

## Agent sessions

A `Start-` command of a sibling module starts a session that keeps running after it returns, in the background of the runspace, under its `-Name`. The other
commands find it by that name: as `-Name` when the session is what they act on (`Stop-`, `Get-`), and as `-Session` when they act on something in
it (`Register-`, `Initialize-ZbxAgentHost`). Both also take the session object that `Get-` or `-PassThru` writes, from the pipeline too
(`Get-ZbxPassiveAgent web-agent | Register-ZbxAgentHandler -KeyName app.health -ScriptBlock { 'ok' }`), and Tab offers the names of the running
sessions of the kind. A handler is registered under a key's name, `-KeyName`, without parameters: it answers the key with any parameters.

```powershell
Import-Module Community.Zabbix.Agent
Start-ZbxPassiveAgent -Name web-agent -HostName web-02 -AllowedPeer '127.0.0.1', '10.0.0.0/24' -Port 30150
Register-ZbxAgentHandler -Session web-agent -KeyName 'app.queue' -ScriptBlock { param($key) "depth of $($key.Parameters[0])" }
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'app.queue[orders]', 'agent.version'
Initialize-ZbxAgentHost -Session web-agent -HostGroup 'Web servers' -InterfaceAddress '10.0.0.7'
```

- `Get-ZbxActiveAgent`, `Get-ZbxPassiveAgent`, `Get-ZbxActiveProxy` and `Get-ZbxPassiveProxy` list the sessions, every one or those a name or a
  wildcard selects (`Get-ZbxPassiveAgent web-*`). `Get-Zbx*Log` and `Clear-Zbx*Log` read and empty each one's log buffer.
- `Stop-` ends a session, as `Remove-Module` and a closing runspace do.
- The next command writes any warnings a session logged while no command ran.

### Start an agent

- `Start-ZbxActiveAgent` asks the server for its host's active checks and pushes their values. It needs no open port.
- `Start-ZbxPassiveAgent` listens on `-Port` (10050) and answers only `-AllowedPeer`, which it requires, as Zabbix's own agent requires `Server=`.
- Both answer `agent.ping`, `agent.version`, `agent.hostname`, and `system.uname`, and the [bundled keys](../reference/bundled-items.md) unless you pass `-NoBundledItems`.
- Both load [plugins](../sdk/08-custom-items.md#load-keys-from-plugins): `-Plugin` names them, `-PluginPath` is their folder, and `-PluginSetting` is each one's settings. A plugin that can't be
  loaded fails the start.

### Answer a key with a scriptblock

`Register-ZbxAgentHandler` adds a scriptblock for a key on an active or a passive agent, and `Unregister-ZbxAgentHandler`
removes it. `Test-ZbxAgentItem` answers a key without a server.

- The first argument is the parsed key, and the last output, as text, is the value.
- A handler that throws makes the key not supported until it answers again.
- A handler registered after the start answers from then on, and a check that runs before it is sent as not supported. To answer from the first check, give
  the `Start-` command the handlers as `-Handler`, which takes `New-ZbxAgentHandler`'s bindings.
- A handler runs in the session's own runspace, with `Community.Zabbix` and the agent module imported, but not your variables, functions, or connections.
  `$script:` variables persist between calls, and a session's handlers run one at a time.
- The scriptblocks go into the agent's `Items`, the same table a C# agent answers from (see [Items](../sdk/08-custom-items.md)). Each replaces a plugin's key or a built-in key of
  the same name, which answers again once the scriptblock is unregistered.

### Provision the host

`Initialize-ZbxAgentHost` creates or reuses the host, its interface, and one item per key the session answers of its own: its built-in keys, its plugins' keys and its scriptblock handlers' keys, not the bundled Zabbix keys, which a template asks for. `Publish-ZbxAgentHost` adds items for later handlers.
`Unpublish-ZbxAgentHost` deletes only what the session created; with `-Stale`, only the items of keys the session no longer answers, asking for each.

## How a scriptblock answers

A session of the `Community.Zabbix.Agent` module is the SDK's agent ([7. Agents](../sdk/07-agents.md)), with the module's logging, clock, and meters.
`Register-ZbxAgentHandler` turns a scriptblock into a handler and adds it to the agent's `Items`, so a scriptblock is answered
exactly as a C# handler is, from the next check on:

```powershell
Import-Module Community.Zabbix.Agent
Start-ZbxPassiveAgent -Name web -HostName web-01 -AllowedPeer '127.0.0.1', '10.0.0.0/24' -Port 10050
Register-ZbxAgentHandler -Session web -KeyName app.health -ScriptBlock { 'ok' }
Register-ZbxAgentHandler -Session web -KeyName app.queue.depth -ScriptBlock { param($key) @(Get-ChildItem "/var/spool/app/$($key[0])").Count }
Test-ZbxAgentItem 'app.queue.depth[orders]' -Session web                 # as the agent answers it, without a server
```

- **Its key and value.** A scriptblock's first argument is the parsed `ZabbixItemKey`, and its last output, as text, is the value.
  A scriptblock that throws answers not supported with its message until it answers again.
- **Where it runs.** In the session's own runspace, with `Community.Zabbix` and the agent module imported, but not your variables,
  functions, or connections. A scriptblock that calls the API must connect itself. `$script:` variables persist between calls, and
  a session's scriptblocks run one at a time.
- **Several keys as a unit.** `New-ZbxAgentHandler` builds a key name and scriptblock binding. A script that writes several is a set of
  keys, piped into one session or several: `.\QueueKeys.ps1 | Register-ZbxAgentHandler -Session web`.
- **C# providers in a session.** `-Plugin`, `-PluginPath`, and `-PluginSetting` on `Start-ZbxActiveAgent` and
  `Start-ZbxPassiveAgent` load plugins ([Load plugins](#load-plugins)). A scriptblock registered under a plugin's key replaces
  it.

## Load plugins

`-Plugin`, `-PluginPath`, and `-PluginSetting` on `Start-ZbxActiveAgent` and `Start-ZbxPassiveAgent` load plugins as a C# agent does
([8. Custom items](../sdk/08-custom-items.md#load-keys-from-plugins)):

```powershell
Start-ZbxActiveAgent -Name web -HostName web-01 -Server zbx-server-01 -Plugin Queues -PluginPath /opt/zabbix-dotnet/plugins `
    -PluginSetting @{ Queues = @{ ConnectionString = 'Server=mq-01' } }
```

`-Plugin` needs `-PluginPath`. A plugin that can't load fails the start. A scriptblock registered under a plugin's key replaces
it.

## Read a session's status

`AgentStatus` holds what the session has delivered and what the server rejected:

```powershell
Start-ZbxActiveAgent -Name 'web-agent' -HostName 'web-01' -Server 'zabbix.example:10051'
Register-ZbxAgentHandler -Session 'web-agent' -KeyName 'app.health' -ScriptBlock { 'ok' }
(Get-ZbxActiveAgent -Name 'web-agent').AgentStatus | Select-Object DeliveredCount, RejectedCount
Stop-ZbxActiveAgent -Name 'web-agent'
```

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

## Check yourself

- You can choose between an active and a passive agent for a given firewall.
- You can say which part is configuration (the items and templates on the server) and which is the agent's: answering keys.
- You know where a handler runs, and what it can't see.
- You know how to start an agent so that a key answers from the server's first check.

## Next

[7. Proxies and connectors](07-proxies.md): run a proxy from a script, and read a connector's stream.
