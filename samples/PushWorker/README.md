<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PushWorker

A worker service whose push agent sends the application's meter and an item of its own. The host builder's door reads the agent's row and its connection string from appsettings.json.

| Shows | Starts at | Needs |
| --- | --- | --- |
| A worker service whose push agent, registered by the host builder's door, sends the application's meter and an item of its own | `builder.AddZabbixPushAgent` | `ConnectionStrings__web-01`, or the server in `appsettings.json` |

## Run it

From the repository root:

```bash
export ConnectionStrings__web-01=…
dotnet run --project samples/PushWorker
```

## Read next

[Configuration](../../docs/sdk/13-configuration.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
