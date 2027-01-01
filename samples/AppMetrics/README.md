<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# AppMetrics

Answers the server's active checks from the application's own metrics: a histogram of how long an order takes, with its
statistics as item keys (`orders.duration.p95[eu]`), the discovery rows of its series (`dotnet.meter.discovery[Orders]`), and a
discovery item of the application's own (`orders.queue.discovery`). A stand-in records an order every second. It starts at
`ZabbixActiveAgent.CreateBuilder` with `AddMeter` and `ConfigureMeters`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_SERVER` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.
- On the server, a host `sample-orders-01` with four items of type *Zabbix agent (active)*, each with an update interval of
  `1m`, the agent's `Meters.Interval`: `orders.duration.p95[eu]` (float), `orders.duration.count[eu]` (unsigned),
  `dotnet.meter.discovery[Orders]` (text) and `orders.queue.discovery` (text). The [LabSetup](../LabSetup/README.md) sample
  creates them: `dotnet run --project samples/LabSetup`.

## Run it

```bash
dotnet run --project samples/AppMetrics                 # for the host sample-orders-01
dotnet run --project samples/AppMetrics -- my-host      # for a host of your own
```

Ctrl+C stops the agent. Without `ZABBIX_SERVER` the program prints how to use it.

## Expected output

```text
Answering the meter Orders and orders.queue.discovery for sample-orders-01 in the active checks of localhost. Press Ctrl+C to stop.
info: Community.Zabbix.Hosting.ZabbixActiveAgentDestination[3200] Active agent sample-orders-01 received 4 item(s), revision 819
23:25:52 sent 2 answer(s), 2 in all
23:26:37 sent 2 answer(s), 4 in all
23:27:32 sent 1 answer(s), 5 in all
23:27:37 sent 3 answer(s), 8 in all
23:28:32 sent 1 answer(s), 9 in all
Stopped after 12 answer(s).
```

The lines that start with `info:` or `warn:` are the agent's own log, which the sample sends to the console with `UseLogging`;
the lines that start with a time are the sample's, read from the agent's `Status`. The two discovery items answer in the first
minute. A histogram's statistics come from the last interval the agent closed, so the first p95 and count follow one
`Meters.Interval` later: allow three minutes. A host the server doesn't know is event 3201, and the sample prints the server's
reason: `the server refused the host: host [nohost] not found`.

## On the server

*Monitoring > Latest data* shows, for `sample-orders-01`:

```text
orders.duration.p95[eu]          0.7
orders.duration.count[eu]        120
dotnet.meter.discovery[Orders]   [{"{#METER}":"Orders","{#INSTRUMENT}":"orders.duration","{#KIND}":"histogram","{#UNIT}":"s","{#REGION}":"eu"}]
orders.queue.discovery           [{"{#QUEUE}":"orders"},{"{#QUEUE}":"refunds"}]
```

The count keeps rising by 60 a minute.

## Clean up

The values stay in the items' history. `dotnet run --project samples/LabSetup -- --cleanup` deletes the host with its history.

## Read next

[Send or answer your application's metrics](../../docs/sdk/07-agents.md#send-or-answer-your-applications-metrics) explains what
this sample uses, and [10. .NET applications](../../docs/sdk/10-dotnet-applications.md) reads the same instruments from other
processes. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
