<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Zabbix concepts

Read this page before either learning path if Zabbix is new to you. It explains the parts of a Zabbix installation, the words the
rest of the documentation uses, and which part of the SDK and the modules works with each one. There's no code here: the same ideas
serve a .NET developer and a PowerShell administrator.

## The parts of a Zabbix installation

```mermaid
flowchart LR
    you["Your program or script"]
    subgraph zabbix["A Zabbix installation"]
        frontend["Frontend and API<br/>HTTPS"]
        server["Server<br/>trapper on TCP 10051"]
        db[("Database")]
        proxy["Proxy"]
        agent["Agent<br/>TCP 10050"]
    end
    you -- "API: read and change configuration" --> frontend
    you -- "Zabbix protocol: send values" --> server
    you -- "Zabbix protocol: read an item" --> agent
    frontend --> db
    server --> db
    server -- "passive checks" --> agent
    agent -- "active checks" --> server
    proxy -- "collects for the server" --> server
```

| Part | What it does |
| --- | --- |
| Server | Receives and collects values, evaluates triggers, and raises problems. Its trapper listens on TCP port 10051. |
| Database | Holds the configuration, the history of every value, and the events. |
| Frontend | The web interface. It also serves the API, at `api_jsonrpc.php`. |
| Agent | Runs on a monitored machine and collects values there. It listens on TCP port 10050 for the server's polls, or connects to the server itself. |
| Proxy | Collects values for the server, from agents and devices in another network or site, and forwards them. |

## Hosts, items, and keys

- A **host** is anything you monitor: a server, an application, a network device, or a service. It has a technical name (the API's
  `host`) and a visible name (the API's `name`). The SDK and the modules call them `HostName` and `VisibleName`.
- An **item** is one measurement on a host, such as free disk space or the number of requests an application served.
- A **key** names what an item collects. `system.cpu.load[all,avg1]` is the key `system.cpu.load` with the parameters `all` and
  `avg1`. Zabbix's agents answer many keys of their own, and you can define your own, such as `app.requests`.
- Each item has a **value type**, such as numeric (unsigned or float), character, log, or text. A value of the wrong type is refused.
- Zabbix keeps each value in the item's **history**, and hourly summaries of numeric values in its **trends**.

In the Zabbix manual: [hosts](https://www.zabbix.com/documentation/7.0/en/manual/config/hosts) and
[items](https://www.zabbix.com/documentation/7.0/en/manual/config/items).

## How values reach the server

Each item has a **type** that says how its values arrive. These are the types the SDK and the modules work with:

| Item type | Who starts the conversation | How it works |
| --- | --- | --- |
| Zabbix agent (passive) | The server | The server connects to the agent on port 10050, asks for a key, and the agent answers. |
| Zabbix agent (active) | The agent | The agent connects to the server on port 10051, asks which keys its host has, collects them, and sends the values. The agent needs no open port. |
| Zabbix trapper | Anyone allowed | A sender, such as Zabbix's `zabbix_sender`, sends values for a host and key to port 10051. The item's allowed hosts list who may send. |

A proxy sits between: agents and senders talk to the proxy as they would to the server, and the proxy passes the values on. An
**active proxy** connects to the server; the server connects to a **passive proxy**.

### Choosing an ingestion path

| Path | Protocol & direction | Credential | Typical use |
| --- | --- | --- | --- |
| Passive agent | Zabbix protocol, server → agent (TCP 10050) | Peer allow-list (optional TLS) | Standard polling inside a reachable network |
| Active agent | Zabbix protocol, agent → server/proxy (TCP 10051) | Peer allow-list (optional TLS) | Hosts behind NAT/firewalls; no inbound port needed |
| Zabbix trapper (`zabbix_sender`) | Zabbix protocol, sender → server/proxy (TCP 10051) | Allowed hosts list (optional TLS) | High-rate batch pushes from scripts and applications |
| `history.push` (7.0+) | HTTPS JSON-RPC API → frontend | API token | Cloud or firewall-restricted senders with only port 443 |
| Dependent item + preprocessing | Internal fan-out inside server/proxy | None (uses master item) | Parsing one JSON or text payload into many metrics |
| Connector (outbound) | HTTP/HTTPS NDJSON, server → your endpoint | Bearer token and/or peer list | Real-time streaming of collected values out of Zabbix |

In the Zabbix manual: [item types](https://www.zabbix.com/documentation/7.0/en/manual/config/items/itemtypes) and
[proxies](https://www.zabbix.com/documentation/7.0/en/manual/concepts/proxy).

## Templates, groups, and discovery

- A **template** is a set of items, triggers, and other definitions that you link to many hosts at once. Zabbix ships templates for
  common systems, such as *Linux by Zabbix agent*.
- Templates are server configuration, which an administrator manages through the API, the modules' object commands, or the
  frontend. An agent answers the keys a template's items ask for; it doesn't create templates.
- A **host group** organizes hosts, and decides which users may see and change them. A **template group** does the same for templates.
- **Low-level discovery** finds things to monitor on a host, such as its file systems or an application's queues. A discovery item
  returns rows, and **prototypes** turn each row into items, triggers, graphs, and even hosts.
- A **macro**, such as `{$TRAPPER.ALLOWED_HOSTS}`, is a named value that items and triggers use, set on a host, a template, or globally.

### Three kinds of discovery

| Mechanism | What it discovers | Who starts it | What it creates |
| --- | --- | --- | --- |
| Autoregistration | New machines or application instances | The active agent connects to the server/proxy | Hosts, group membership, and linked templates |
| Network discovery | Hosts and services on IP ranges | The server or proxy scans subnets | Hosts, interfaces, groups, and linked templates |
| Low-level discovery (LLD) | Entities *inside* one host (disks, queues, containers) | An item/rule on the host (often fed by JSON) | Items, triggers, graphs, and host prototypes |

In the Zabbix manual: [templates](https://www.zabbix.com/documentation/7.0/en/manual/config/templates) and
[discovery](https://www.zabbix.com/documentation/7.0/en/manual/discovery).

## Triggers, problems, and events

- A **trigger** is an expression over item values, such as "the average load over five minutes is above 5".
- When a trigger's expression becomes true, Zabbix opens a **problem** and records an **event**. When it becomes false, the problem
  resolves.
- An **action** reacts to events, for example by sending a message through a **media type**, such as email.
- People **acknowledge** a problem to say they're working on it, and can add a message, change its severity, or close it.

In the Zabbix manual: [triggers](https://www.zabbix.com/documentation/7.0/en/manual/config/triggers).

## Operations, governance, and security

Production Zabbix setups pair monitoring data with these operational objects:

- **Maintenance windows** silence notifications (or pause data collection) for selected hosts, host groups, or problem tags during planned changes.
- **Tags** label hosts, templates, items, triggers, and events; they drive alert routing, maintenance matching, permission filters, correlation, and SLA scoping.
- **Trigger dependencies and event correlation** cut alert noise: dependencies suppress downstream triggers when a parent fails, and global correlation rules match tags to close or suppress redundant problems.
- **Proxy groups** (7.0+) group multiple proxies behind one logical assignment, balancing hosts across them and failing over automatically when a proxy goes offline.
- **Host inventory** stores asset metadata (OS, serial number, location, rack, contact) populated manually, from item values, or synced from a CMDB.
- **IT services and SLAs** roll problem tags up into business-service trees and compute uptime, downtime, error budget, and service-level indicators (SLIs) over reporting periods.
- **Webhooks and escalations** turn actions into multi-step notifications and bi-directional integrations with ticketing or chat tools (such as Jira, ServiceNow, Slack, or Teams).
- **User roles, user groups, and tag filters** enforce least privilege: roles allow-list specific API methods, and user groups scope access to host/template groups and event tags.
- **Secret macros, external vaults, and MFA** keep credentials out of plain text: secret macros are write-only via the API, vault macros resolve from HashiCorp Vault or CyberArk, and MFA enforces TOTP or Duo sign-in.
- **Unsupported items** enter a failed state when a check errors or times out, keeping their error text until the next successful poll; auditing them is a standard operational check.

## The two ways to talk to Zabbix

Zabbix speaks two protocols, and Community Zabbix has a client for each.

| | The API | The Zabbix protocol |
| --- | --- | --- |
| Reaches | The frontend, over HTTP or HTTPS | A server, a proxy, or an agent, over TCP |
| Format | JSON-RPC requests, such as `host.get` and `item.create` | Framed messages, such as a sender's values or an agent's answer |
| Use it to | Read and change configuration, and read history, problems, and events | Send values, read an agent's item, and ask a server for its status and queue |
| Credential | An API token, or a user name and password | None for most requests; an API token for a server's status and queue. TLS with a pre-shared key or certificates protects the connection. |

In the Zabbix manual: [the API](https://www.zabbix.com/documentation/7.0/en/manual/api).

## Where each part is in the SDK and the modules

| To | .NET package and class | PowerShell module and commands |
| --- | --- | --- |
| Read and change configuration through the API | `Community.Zabbix.Sdk`: `ZabbixClient` | `Community.Zabbix`: the `Get-`, `New-`, `Set-`, and `Remove-Zbx` commands |
| Manage templates, and link them to hosts | `Community.Zabbix.Sdk`: `ZabbixClient` | `Community.Zabbix`: `New-ZbxTemplate`, `Add-ZbxHostTemplate`, `Export-` and `Import-ZbxConfiguration` |
| Read latest values and history, and watch new ones | `Community.Zabbix.Sdk`: `ZabbixClient` and `ZabbixWatcher` | `Community.Zabbix`: `Get-ZbxHistory`, `Start-ZbxWatch` |
| Send values to a trapper item | `Community.Zabbix.Wire`: `ZabbixWireClient` | `Community.Zabbix`: `Send-ZbxData` |
| Read an item from an agent | `Community.Zabbix.Wire`: `ZabbixWireClient` | `Community.Zabbix`: `Get-ZbxAgentItem` |
| Ask a server for its status and queue | `Community.Zabbix.Wire`: `ZabbixWireClient` | `Community.Zabbix`: `Get-ZbxServerStatus`, `Get-ZbxQueue` |
| Collect values on a schedule and send them | `Community.Zabbix.Agent`: `ZabbixPushAgent` | |
| Answer the server's active checks | `Community.Zabbix.Agent`: `ZabbixActiveAgent` | `Community.Zabbix.Agent`: `Start-ZbxActiveAgent` |
| Answer the server's polls | `Community.Zabbix.Proxy`: `ZabbixPassiveAgent` | `Community.Zabbix.Agent`: `Start-ZbxPassiveAgent` |
| Run a proxy | `Community.Zabbix.Proxy`: `ZabbixActiveProxy`, `ZabbixPassiveProxy` | `Community.Zabbix.Proxy`: `Start-ZbxActiveProxy`, `Start-ZbxPassiveProxy` |
| Take values from senders, or a connector's stream | `Community.Zabbix.Proxy`: a push agent's trapper, the connector endpoint | `Community.Zabbix.Proxy`: `Read-ZbxConnectorStream` |

[Features](../reference/features.md) lists everything each package and module does.

## Next steps

- [Run a lab server](lab.md) to try what you read on a server of your own.
- Pick your path: [the .NET SDK](../sdk/README.md) or [the PowerShell modules](../powershell/README.md).
- [Zabbix's own manual](https://www.zabbix.com/documentation/current/en/manual) explains each concept in full.
