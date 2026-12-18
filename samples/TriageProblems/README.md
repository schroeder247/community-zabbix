<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# TriageProblems

Lists the open problems of high severity or worse that nobody has acknowledged, most severe first. With --ack, it acknowledges them all, with a message, in one call.

| Shows | Starts at | Needs |
| --- | --- | --- |
| List open, unacknowledged problems of high severity or worse, and acknowledge them with a message | `Problems.GetAsync`, `Events.AcknowledgeAsync` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; `--ack` to acknowledge |

## Run it

From the repository root:

```bash
export ZABBIX_URL=https://zabbix.example/
export ZABBIX_API_TOKEN=<your API token>
dotnet run --project samples/TriageProblems            # add -- --ack to acknowledge them
```

It prints one line per problem: its severity, its event id, its name and its tags, and then the count. With `--ack` it
acknowledges every listed problem in one `event.acknowledge` call, and adds a message to each one's history.

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[Read objects](../../docs/sdk/02-api-client.md#read-objects) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
