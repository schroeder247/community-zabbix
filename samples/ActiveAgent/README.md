<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ActiveAgent

Asks the server which active checks a host has, and answers them. Your keys sit beside Zabbix's own. With ZABBIX_AGENT_CONF naming a zabbix_agentd.conf or zabbix_agent2.conf, the agent takes its server, host name, timeouts, key rules and TLS settings from that file, as Zabbix's agent on the same host does.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Answer your own item keys in active checks, with the settings of Zabbix's agent configuration file when one is given | `ZabbixActiveAgent.CreateBuilder`, `AddZabbixAgentFile` | `ZABBIX_SERVER`, or `ZABBIX_AGENT_CONF` naming a `zabbix_agentd.conf` |

## Run it

From the repository root:

```bash
export ZABBIX_SERVER=zabbix.example
export ZABBIX_AGENT_CONF=…
dotnet run --project samples/ActiveAgent
```

## Read next

[Agents](../../docs/sdk/07-agents.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
