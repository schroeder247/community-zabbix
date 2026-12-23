<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# RelayHost

A relay in a worker service. The senders of a site send their values to its trapper, a listener the host runs, and its push
agent keeps them in its store and sends them on to the server, again and again while the server is away. One call on the host
builder, `builder.AddZabbixPushAgent("relay")`, reads the agent's row and its connection string from `appsettings.json`, and the
trapper is the row's `Trapper` section.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- The [lab server](../../docs/start/lab.md), or another Zabbix server whose trapper port 10051 this machine reaches.
- On the server, a host `sample-web-01` with a trapper item `app.requests`. The [LabSetup](../LabSetup/README.md) sample creates
  them: `dotnet run --project samples/LabSetup`.

## Run it

```bash
dotnet run --project samples/RelayHost
```

`dotnet run` starts the program in the Development environment, which `Properties/launchSettings.json` sets, so
`appsettings.Development.json` is read over `appsettings.json`. The first file holds the lab's addresses and the second the
shape of a production file, whose names (`zbx-server-01`, `zabbix.example`) stand for yours. For a server of your own, change
the addresses in `appsettings.Development.json`, or set the same keys in the environment. In Development the relay's trapper
listens on port 10062, since the lab's server holds 10051 on the same machine, and admits this machine alone. The server is the
connection string `relay`, so `export ConnectionStrings__relay=zabbix.example:10051` names another one.

Then send the relay a value from another terminal, with `zabbix_sender` or the [SendValues](../SendValues/README.md) sample:

```bash
ZABBIX_SERVER=127.0.0.1:10062 dotnet run --project samples/SendValues -- sample-web-01 app.requests 8
```

Ctrl+C stops the relay, which first sends what it still holds.

## Expected output

```text
info: Community.Zabbix.ZabbixListener[6000]
      Listening on 0.0.0.0:10062, accepting Unencrypted, peers 127.0.0.1
info: Community.Zabbix.Hosting.ZabbixSourcePump[3000]
      Agent started with 2 source(s)
```

The SendValues command prints the relay's answer, which it gives once it holds the value:

```text
Sent 8 to app.requests of sample-web-01 at 127.0.0.1:10062: processed 1, failed 0 of 1
```

And the relay logs the delivery to the server:

```text
dbug: Community.Zabbix.ZabbixWireClient[1000]
      Sending 1 value(s) to localhost:10051
dbug: Community.Zabbix.ZabbixWireClient[1001]
      Sent 1 value(s) to localhost:10051: processed 1, failed 0
```

The lines that start with `dbug:` are the wire client's, which `appsettings.Development.json` turns on so that each delivery
shows; a production file leaves them off. A value the server refuses is event 1002, a warning, and a server that is away is
event 3104 for each attempt.

## On the server

*Monitoring > Latest data* shows 8 for `app.requests` of `sample-web-01`.

## Clean up

The value stays in the item's history. `dotnet run --project samples/LabSetup -- --cleanup` deletes the host with its history.

## Read next

[12. Listeners](../../docs/sdk/12-listeners.md) explains what this sample uses, and its
[exercise 12.1](../../docs/sdk/12-listeners.md#try-it) continues from here: it stops the server and watches the relay keep and
resend its values. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
