<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PushWorker

A worker service whose push agent sends a value of its own, the instruments of the application's meter, and the results of the
application's health checks. One call on the host
builder, `builder.AddZabbixPushAgent("orders")`, reads the agent's row `Zabbix:PushAgents:orders` and the connection string
`orders` from `appsettings.json`; the agent's poll, its meter and its health reports
(`AddHealthReports`) are added in code.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- The [lab server](../../docs/start/lab.md), or another Zabbix server whose trapper port 10051 this machine reaches.
- On the server, a host `sample-push-01` with the trapper items `app.memory` and `orders.placed`, the trapper items and the
  rule of the health reports, `dotnet.health.…`, and the two trapper discovery rules the rows of the
  meter go to. The [LabSetup](../LabSetup/README.md) sample creates them:
  `dotnet run --project samples/LabSetup`.

## Run it

```bash
dotnet run --project samples/PushWorker
```

`dotnet run` starts the program in the Development environment, which `Properties/launchSettings.json` sets, so
`appsettings.Development.json` is read over `appsettings.json`. The first file holds the lab's addresses and the second the
shape of a production file, whose names (`zbx-server-01`, `zabbix.example`) stand for yours. For a server of your own, change
the addresses in `appsettings.Development.json`, or set the same keys in the environment. The server is the connection string
`orders`, so `export ConnectionStrings__orders=zabbix.example:10051` names another one. Ctrl+C stops the worker, which first
sends what it still holds.

## Expected output

```text
info: Community.Zabbix.Hosting.ZabbixSourcePump[3000]
      Agent started with 3 source(s)
dbug: Community.Zabbix.ZabbixWireClient[1000]
      Sending 1 value(s) to localhost:10051
dbug: Community.Zabbix.ZabbixWireClient[1001]
      Sent 1 value(s) to localhost:10051: processed 1, failed 0
dbug: Community.Zabbix.ZabbixWireClient[1000]
      Sending 4 value(s) to localhost:10051
dbug: Community.Zabbix.ZabbixWireClient[1001]
      Sent 4 value(s) to localhost:10051: processed 4, failed 0
```

This is part of the first minute's log, without the lines of events 1100 and 1101, which give each frame's size. The lines that
start with `dbug:` are the wire client's, which `appsettings.Development.json` turns on so that each delivery shows; a
production file leaves them off. `app.memory` goes every 30 seconds and `orders.placed` every minute, the `Meters:Interval` of
`appsettings.json`; the four values sent together are the meter's value and its discovery rows. A health
report goes five seconds after the start and then every 30 seconds. A value the server refuses is a
warning, with the server the worker reached:

```text
warn: Community.Zabbix.ZabbixWireClient[1002]
      Zabbix reported 1 of 1 value(s) failed at localhost:10051
```

That warning means the server has no host `sample-push-01`, or the host no trapper item or discovery rule with the key.

## On the server

*Monitoring > Latest data* shows `app.memory` and `orders.placed` for `sample-push-01`. `orders.placed` is the sum of a counter
the sample adds to every 5 seconds. `dotnet.health.status` is the application's health, 2 for healthy, 1 for degraded and 0 for
unhealthy, and `dotnet.health.status[order-desk]` the same for the sample's one check. `dotnet.health.report` has the whole report
as JSON.

## Clean up

The values stay in the items' history. `dotnet run --project samples/LabSetup -- --cleanup` deletes the host with its history.

## Read next

[13. Configuration](../../docs/sdk/13-configuration.md) explains what this sample uses, and
[7. Agents](../../docs/sdk/07-agents.md) the push agent and
[its health reports](../../docs/sdk/07-agents.md#send-or-answer-the-applications-health). The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
