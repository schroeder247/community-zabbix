<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# WmiQueries

A passive agent that answers WMI through the named queries of queries.json: win.wmi.get[<query>] as a JSON array for dependent items, and win.wmi.discovery[<query>] as discovery rows, a macro per property. The examples: the system (os); IIS's worker processes with their application pools in the command line (iisPools), which Zabbix's proc.* keys can't match on Windows; and a DNS server's zones and A records (dnsZones, dnsRecords). Set "machine" to ask another machine, with ZABBIX_WMI_USER and ZABBIX_WMI_PASSWORD unless the agent's own account may.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Answer named WMI queries, on this machine or another, as JSON and discovery rows: IIS's worker processes by application pool, a DNS server's zones | `ZabbixPassiveAgent.CreateBuilder` | Windows; `ZABBIX_SERVER`; `queries.json` |

## Run it

From the repository root:

```bash
export ZABBIX_SERVER=zabbix.example
dotnet run --project samples/WmiQueries
```

## Read next

[Items](../../docs/sdk/08-custom-items.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
