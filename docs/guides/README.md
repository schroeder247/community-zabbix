<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Advanced guides

The chapters of [the .NET path](../sdk/README.md) teach one part of the SDK at a time. These guides each solve one real
problem with several parts together, and start with why you would build it at all.

| Guide | The problem it solves |
| --- | --- |
| [Feed your own checks into network discovery](network-discovery.md) | Zabbix can't recognize your devices, and you want its discovery actions to create the hosts |
| [Poll devices Zabbix can't reach](protocol-gateway.md) | The devices speak a protocol no Zabbix poller knows, and there are too many for a script each |
| [Run remote commands through a proxy](remote-commands.md) | Operators should act on a remote device from the frontend, without a shell being open to them |
| [Let agents register themselves](self-registering-agents.md) | Instances of an application come and go faster than anyone can create hosts |
| [Explore the Zabbix database](explore-the-database.md) | You need totals and rankings across every item or trigger, which the API doesn't compute |
| [Keep hosts in step with Active Directory](active-directory-hosts.md) | The directory already knows every Windows machine, and someone still adds, renames and disables the hosts by hand |
| [Manage agents and proxies on a web page](web-ui.md) | People must set up, change or watch your agents and proxies without editing files or restarting a service |
| [Run a service in production](run-in-production.md) | Your service works on your machine, and must survive restarts, outages and a container's stop |
| [Move from Zabbix's tools](move-from-zabbix-tools.md) | Scripts around `zabbix_sender`, `zabbix_get` and `curl`, or an agent and its file, should become .NET without a gap |
| [Keep secrets and rotate them](secrets-and-rotation.md) | Tokens, pre-shared keys and certificates must change without an outage, and never reach a log |
| [Send a lot of values](high-throughput.md) | Values arrive late or get lost under load, and you need to know which number to change |
| [Ship agent plugins](ship-agent-plugins.md) | Teams add item keys to one agent, each with its own releases |
| [Discover entities inside a host with LLD and dependent items](lld-and-dependent-items.md) | Monitor dynamic queues, tenants, or shards from one JSON snapshot without polling each one separately |
| [Run automation with least-privilege roles, tag filters, and expiring tokens](least-privilege-automation.md) | Replace shared admin credentials with scoped API allow-lists, tag-filtered groups, and expiring tokens |
| [Cut alert noise with event correlation, actions, and webhooks](alert-noise-and-correlation.md) | Suppress duplicate symptom alerts and wire tested webhook notifications without manual UI clicks |
| [From Python (`zabbix_utils` / `pyzabbix`) to clean C# and PowerShell](from-python-to-csharp-and-powershell.md) | Translate 14 real-world Python automation scripts into idiomatic C# and PowerShell one-liners |

The first three build one program, a gateway for a remote site. Each also stands alone. The one
for Active Directory is a Windows service that uses the API instead of an agent or a proxy.

## Before you write an agent or a proxy

Custom code is code you operate. Use what Zabbix has when it fits:

| You need to | Use | Not |
| --- | --- | --- |
| Read a JSON or text endpoint | An HTTP agent item with preprocessing | A custom agent |
| Read a standard SNMP, IPMI, SSH or ODBC source | Zabbix's own item types, on a server or Zabbix's proxy | A custom proxy |
| Send a result from a job that already runs | [The wire client](../sdk/05-wire-client.md) and a trapper item | An agent that waits between jobs |

Write your own when the value lives inside your process, when the protocol isn't one Zabbix speaks, or when what you find
must become hosts.

## Choose where your code runs

```mermaid
flowchart TD
    start["Where is the value?"] -->|"Inside one application or machine"| who["Who sets the keys and intervals?"]
    start -->|"On other devices"| many["Do the devices need hosts of their own?"]
    who -->|"The server"| active["Active agent"]
    who -->|"The application"| push["Push agent"]
    many -->|"No"| lld["Active agent with a discovery item"]
    many -->|"Yes"| proxy["Custom proxy"]
```

| | Custom agent | Custom proxy |
| --- | --- | --- |
| Speaks for | One host, itself | Every host the server assigns to it |
| Learns what to collect from | `active checks`: its own items | `proxy config`: the items of all its hosts |
| Can create hosts through | Autoregistration, its own host only | Network discovery and autoregistration, any host |
| Runs commands for | Itself | Its hosts, through [remote commands](remote-commands.md) |
| Costs you | One registration in your application | A process to run at each site, and its scheduling |

Two consequences decide most cases:

- **An agent can't report for another host's network identity.** If ten controllers sit behind one gateway and each needs its
  own triggers, maintenance and address, use a proxy.
- **A proxy of yours polls nothing by itself.** The SDK's proxies carry configuration, values and tasks. They don't run SNMP,
  ICMP or agent checks, so hosts that need those belong on one of Zabbix's own proxies, which can run beside yours.

Next: [Feed your own checks into network discovery](network-discovery.md).
