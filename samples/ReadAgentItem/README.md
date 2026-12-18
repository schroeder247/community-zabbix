<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ReadAgentItem

Reads one item from an agent, as zabbix_get does. The agent must allow this address in its Server setting.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Read an item from an agent | `new ZabbixWireClient` | An agent, as an argument |

## Run it

From the repository root:

```bash
dotnet run --project samples/ReadAgentItem -- web-01 system.uname   # the agent, and the key to read
```

## Read next

[The wire client](../../docs/sdk/05-wire-client.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
