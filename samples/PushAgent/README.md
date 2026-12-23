<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PushAgent

Samples a value every 30 seconds and sends it to a trapper item, keeping each value until the server has it. It starts at
`ZabbixPushAgent.CreateBuilder` with `AddServerActive` and `AddPoll`, and shows what happens with `UseLogging` and the agent's
`Status`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_SERVER` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.
- On the server, a host `sample-web-01` with a trapper item `app.memory`. The [LabSetup](../LabSetup/README.md) sample creates
  them: `dotnet run --project samples/LabSetup`.

## Run it

```bash
dotnet run --project samples/PushAgent                 # for the host sample-web-01
dotnet run --project samples/PushAgent -- my-host      # for a host of your own
```

Ctrl+C stops the agent, which first sends what it still holds. Without `ZABBIX_SERVER` the program prints how to use it.

## Expected output

```text
Sending app.memory for sample-web-01 to localhost every 30 seconds. Press Ctrl+C to stop.
info: Community.Zabbix.Hosting.ZabbixSourcePump[3000] Agent started with 2 source(s)
23:24:20 sent 1 value(s), 1 in all
23:24:50 sent 1 value(s), 2 in all
Stopped after 2 value(s).
```

The lines that start with `info:` or `warn:` are the agent's own log, which the sample sends to the console with `UseLogging`;
the lines that start with a time are the sample's, read from the agent's `Status`. A value the server refuses is a warning,
event 1002, and it means the server has no such host, or the host no trapper item `app.memory`:

```text
warn: Community.Zabbix.ZabbixWireClient[1002] Zabbix reported 1 of 1 value(s) failed at localhost:10051
```

A server that can't be reached is event 3104, once for each attempt, and the agent keeps the value and tries again:

```text
warn: Community.Zabbix.ZabbixWireClient[3104] Delivery of 1 value(s) not acknowledged (attempt 1); retrying in 0.2 s
```

## On the server

*Monitoring > Latest data* shows `app.memory` for `sample-web-01`, the bytes the garbage collector holds, with a new value every
30 seconds.

## Clean up

The values stay in the item's history. `dotnet run --project samples/LabSetup -- --cleanup` deletes the host with its history.

## Read next

[7. Agents](../../docs/sdk/07-agents.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
