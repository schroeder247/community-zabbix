<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PushAgent

Samples a value every 30 seconds and sends it to a trapper item, keeping it until the server has it.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Sample a value on a schedule and send it | `ZabbixPushAgent.CreateBuilder` | `ZABBIX_SERVER` |

## Run it

From the repository root:

```bash
export ZABBIX_SERVER=zabbix.example
dotnet run --project samples/PushAgent
```

## Read next

[Agents](../../docs/sdk/07-agents.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
