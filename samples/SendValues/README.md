<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# SendValues

Sends one value to a trapper item, as `zabbix_sender` does, and prints the server's counts. It starts at `new ZabbixWireClient`
and `SendAsync`, with the item's key typed as `ZabbixItemKey<long>`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_SERVER` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.
- On the server, a host `sample-web-01` with a trapper item `app.requests`. The [LabSetup](../LabSetup/README.md) sample creates
  them: `dotnet run --project samples/LabSetup`.

## Run it

```bash
dotnet run --project samples/SendValues                                   # 42 to app.requests of sample-web-01
dotnet run --project samples/SendValues -- sample-web-01 app.requests 0   # a host, a key and a value of your own
```

`ZABBIX_SERVER` may name a port, as in `127.0.0.1:10062`. Without the variable, or with a value that isn't a whole number, the
program prints how to use it and sends nothing.

## Expected output

```text
Sent 42 to app.requests of sample-web-01 at localhost: processed 1, failed 0 of 1
```

When the server refuses the value, the counts say so, the program lists the reasons there are, and the exit code is 1:

```text
Sent 42 to app.requests of nohost at localhost: processed 0, failed 1 of 1
The server refused the value. Either it has no host nohost, the host has no trapper item app.requests, the item's allowed
hosts don't admit this address, or the item is seconds old and the server hasn't loaded it yet.
```

## On the server

*Monitoring > Latest data* shows 42 for `app.requests` of `sample-web-01`. The lab's trigger *Many requests on sample-web-01*
fires while the value is over 40, so *Monitoring > Problems* shows a problem of high severity, which the
[TriageProblems](../TriageProblems/README.md) sample lists. Send 0 to close it.

## Clean up

The value stays in the item's history. `dotnet run --project samples/LabSetup -- --cleanup` deletes the host with its history.

## Read next

[5. The wire client](../../docs/sdk/05-wire-client.md) explains what this sample uses. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
