<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PassiveAgent

Listens on port 10050 and answers the server's polls. Only the addresses you name may poll it.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Answer the server's polls | `ZabbixPassiveAgent.CreateBuilder` | Nothing |

## Run it

From the repository root:

```bash
dotnet run --project samples/PassiveAgent
```

## Read next

[Agents](../../docs/sdk/07-agents.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
