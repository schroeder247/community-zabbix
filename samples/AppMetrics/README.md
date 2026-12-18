<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# AppMetrics

Answers the server's active checks on the application's own metrics: a histogram of how long an order takes, its statistics as item keys (orders.duration.p95[eu]), discovery rows for its series (dotnet.meter.discovery[Orders]), and a discovery item of the application's own (orders.queue.discovery). On the server, web-01's items are of type "Zabbix agent (active)", with an update interval of one minute, the agent's Meters.Interval.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Answer an application's histogram, its discovery rows, and a discovery item of its own in active checks | `ZabbixActiveAgent.CreateBuilder` | `ZABBIX_SERVER` |

## Run it

From the repository root:

```bash
export ZABBIX_SERVER=zabbix.example
dotnet run --project samples/AppMetrics
```

## Read next

[Monitor .NET applications](../../docs/sdk/10-dotnet-applications.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
