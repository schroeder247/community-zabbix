<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# SendValues

Sends one value to a trapper item, as zabbix_sender does. The host and the trapper item must exist on the server.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Send a value to a trapper item | `new ZabbixWireClient` | `ZABBIX_SERVER` |

## Run it

From the repository root:

```bash
export ZABBIX_SERVER=zabbix.example
dotnet run --project samples/SendValues
```

## Read next

[The wire client](../../docs/sdk/05-wire-client.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
