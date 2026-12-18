<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# RelayHost

A relay in a worker service: the senders of a site send their values to its trapper, a listener the host runs, and its push agent keeps them in its store and sends them on to the server, again while the server is away. The agent is registered by its door on the host builder, which reads its row and its connection string from appsettings.json, and the trapper is the row's Trapper section.

| Shows | Starts at | Needs |
| --- | --- | --- |
| A worker service that relays senders' values to the server: a push agent's trapper takes them, and the agent's store keeps them until the server has them | `builder.AddZabbixPushAgent`, `WithTrapper` | `ConnectionStrings__relay`, or the server in `appsettings.json`; the senders' addresses in its `Trapper` |

## Run it

From the repository root:

```bash
export ConnectionStrings__relay=…
dotnet run --project samples/RelayHost
```

## Read next

[Listeners](../../docs/sdk/12-listeners.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
