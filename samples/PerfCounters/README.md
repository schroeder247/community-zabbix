<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PerfCounters

A passive agent that answers Windows performance counters. win.perf.discovery[Processor] lists the category's instances as {#INSTANCE} rows; win.perf.get[Processor] answers every counter of every instance as one JSON document, which dependent item prototypes read with JSONPath, such as $['{#INSTANCE}']['% Processor Time']. Give win.perf.get a timeout of 5 s: a category's first read takes its second sample a second after the first.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Answer Windows performance counters: a category's instances as discovery rows, and every counter of every instance as one JSON document for dependent items | `ZabbixPassiveAgent.CreateBuilder` | Windows; `ZABBIX_SERVER`; an item timeout of 5 s |

## Run it

From the repository root:

```bash
export ZABBIX_SERVER=zabbix.example
dotnet run --project samples/PerfCounters
```

## Read next

[Items](../../docs/sdk/08-custom-items.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
