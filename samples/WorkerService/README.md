<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# WorkerService

The same pieces in an application with a host: named API clients and a hosted agent, bound from configuration. The Metrics section of appsettings.json enables the runtime's meter for the agent, which answers its instruments' keys.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Named clients and a hosted agent bound from `appsettings.json` | `services.AddZabbixClients`, `AddZabbixAgents`, `AddZabbixActiveAgent` | `Zabbix__Clients__prod__ApiToken` |

## Run it

From the repository root:

```bash
export Zabbix__Clients__prod__ApiToken=…
dotnet run --project samples/WorkerService
```

## Read next

[Configuration](../../docs/sdk/13-configuration.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
