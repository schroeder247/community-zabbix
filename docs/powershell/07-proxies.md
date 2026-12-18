<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 7. Proxies and connectors

**The PowerShell path** · Chapter 7 of 8 · Before this: [6. Agents](06-agents.md)

## Why it's included

A proxy collects for a server: at a remote site, behind a firewall, or for checks no agent can run. The
`Community.Zabbix.Proxy` module runs the SDK's proxies as sessions, so a script can be a Zabbix proxy whose checks are
scriptblocks, for example checking web sites or querying an internal API. Zabbix 7.0 and later can also stream events and
history to an HTTP endpoint (a connector), and the module parses that stream into objects.

## What it can do

| Task | Where |
| --- | --- |
| Run an active or passive proxy as a session | [Start a proxy](#start-a-proxy) |
| Upload values and discovery data from scriptblocks, and run the server's tasks | [Start a proxy](#start-a-proxy) |
| Speak the proxy protocol once, with no session | [Speak the proxy protocol without a session](#speak-the-proxy-protocol-without-a-session) |
| Parse a connector's stream of events and values | [Read a connector stream](#read-a-connector-stream) |

## Start a proxy

The `Community.Zabbix.Proxy` module runs a proxy as a session, kept under its `-Name`:

```powershell
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer 'zbx-server-01' -AllowedPeer '10.0.0.0/24' -Version '7.4'
Get-ZbxPassiveProxy -Name 'dmz-proxy'
Stop-ZbxPassiveProxy -Name 'dmz-proxy'
```

- `Start-ZbxPassiveProxy` listens on `-Port` (10051), and requires `-AllowedServer` and `-Version`.
  Only the `-AllowedServer` addresses may push the configuration and pull the data; `-AllowedPeer` admits the agents and
  senders that report to the proxy. `Write-ZbxPassiveProxyHistory`
  queues values for the server to pull.
- `Start-ZbxActiveProxy` runs a `ZabbixActiveProxy` with no trapper (`UseTrapper` off). It pulls the configuration every
  `-RefreshInterval` (60 s), which `Set-ZbxActiveProxy` changes from the next pull, and uploads what
  `Register-ZbxActiveProxyDataProvider` scriptblocks return, every second. `Register-ZbxActiveProxyTaskHandler` runs the server's tasks.
  It returns once the server has answered the first pull, waiting up to `-Timeout` (30 s). A refusal returns the session with a
  warning that carries the server's words, and the proxy keeps asking. With no answer by `-Timeout`, the proxy is stopped and the
  command fails with an OperationTimeout error. `-NoWait` returns as soon as the proxy runs.


## Speak the proxy protocol without a session

`Receive-ZbxProxyConfig` and `Send-ZbxProxyData` speak the protocol once, with no session. `New-ZbxProxyHistoryItem` and `New-ZbxProxyData`
  build what they send.

## Read a connector stream

`Read-ZbxConnectorStream`, in the `Community.Zabbix.Proxy` module, parses a connector's newline-delimited JSON into item values and
events, piped or from a file. It isn't an HTTP listener, and no command runs a trapper.

```powershell
Get-Content connector.ndjson | Read-ZbxConnectorStream -ItemHandler { '{0} = {1}' -f $_.Name, $_.Value }
```

## Try it

**Exercise 7.1: Run a proxy from a script.** Follow the [PowerShellProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/PowerShellProxy)
sample. Its `-Setup` step is configuration: it creates the proxy and what it monitors with `Community.Zabbix` commands. Its
`-Server` step starts the active proxy session that checks the web sites.

<details>
<summary>Solution</summary>

Against the [lab](../start/lab.md), with an inventory of one site, the lab's own frontend:

```powershell
Import-Module Community.Zabbix, Community.Zabbix.Proxy
Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken (Read-Host -AsSecureString 'API token')
'{ "sites": [ { "name": "frontend", "url": "http://localhost:8080/" } ] }' | Set-Content ./inventory.json
./samples/PowerShellProxy/CustomProxy.ps1 -Setup
./samples/PowerShellProxy/CustomProxy.ps1 -Server localhost:10051 -Inventory ./inventory.json
Start-Sleep -Seconds 120
Get-ZbxItem -Host sites | Format-Table Key, LastValue
Stop-ZbxActiveProxy -Name sites-proxy
```

After the server takes the new proxy into its configuration and the session's first discovery, the host `sites` has the items
`site.http.status[frontend]`, with `200`, and `site.http.time[frontend]`, with the seconds the frontend took to answer. The
session logs a warning first, as the server refuses the proxy's version and names its own, which the session then uses.

</details>

## Check yourself

- You can say when a remote site needs a proxy rather than agents that reach the server.
- You can find, read the log of, and stop each session you started.

## Next

[8. Automation](08-automation.md): run scripts unattended, in parallel, encrypted and observed.
