<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# WatchValues

Polls a group's items and prints each new value until you press Ctrl+C.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Print each new value of a host group | `new ZabbixClient` | `ZABBIX_URL`, `ZABBIX_API_TOKEN` |

## Run it

From the repository root:

```bash
export ZABBIX_URL=https://zabbix.example/
export ZABBIX_API_TOKEN=<your API token>
dotnet run --project samples/WatchValues -- "Linux servers"   # the host group to watch
```

## Read next

[The tree and the watcher](../../docs/sdk/06-read-and-watch-values.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
