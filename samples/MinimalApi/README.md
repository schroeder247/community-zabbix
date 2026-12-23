<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# MinimalApi

An ASP.NET Core application with a keyed API client from configuration, an endpoint that reads the hosts through it, a Zabbix
connector's events handled by a service, and the client's health check. It starts at `builder.AddZabbixClient`,
`builder.AddZabbixConnector` and `MapZabbixConnector`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_API_TOKEN` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.
- `curl`, for the requests below.

## Run it

```bash
export Zabbix__Clients__prod__ApiToken="$ZABBIX_API_TOKEN"
dotnet run --project samples/MinimalApi
```

In PowerShell the first line is `$env:Zabbix__Clients__prod__ApiToken = $env:ZABBIX_API_TOKEN`. Without the token the program
prints these two commands and stops with exit code 2. A connection string does both settings at once and wins over the files:
`export ConnectionStrings__prod="Endpoint=http://localhost:8080/;ApiToken=$ZABBIX_API_TOKEN"`.

`dotnet run` starts the program in the Development environment, which `Properties/launchSettings.json` sets, so
`appsettings.Development.json` is read over `appsettings.json`. The first file holds the lab's addresses and the second the
shape of a production file, whose names (`zbx-server-01`, `zabbix.example`) stand for yours. For a server of your own, change
the addresses in `appsettings.Development.json`, or set the same keys in the environment.

The application listens on `http://localhost:5000`. In another terminal, read the hosts and the health check, and post one event
to the connector endpoint, `/zabbix/events`, as a server's connector would:

```bash
curl http://localhost:5000/hosts
curl http://localhost:5000/healthz
printf '%s\n' '{"clock":1797888000,"ns":1,"value":1,"eventid":5,"name":"test problem","severity":3,"hosts":[{"host":"web-01","name":"web-01"}],"groups":["g"],"tags":[]}' \
    | curl -X POST --data-binary @- http://localhost:5000/zabbix/events
```

Ctrl+C stops the application.

## Expected output

The first two requests print the hosts the token's user may read, here the lab's own host and those of
[LabSetup](../LabSetup/README.md), and the health check's answer:

```text
["sample-web-01","sample-orders-01","sample-push-01","sample-worker-01","sample-branch-01","Zabbix server"]
Healthy
```

The application logs where it listens, and the posted event, which its `ProblemLog` service handles:

```text
info: Microsoft.Hosting.Lifetime[14]
      Now listening on: http://localhost:5000
warn: ProblemLog[1115223568]
      Problem 5: test problem
```

## On the server

The sample only reads. For a server to post its events here, create a connector for events whose URL is this endpoint, add the
server's address to `Zabbix:Connectors:events:AllowedPeers` (the file admits `127.0.0.1` and `10.0.0.0/8`), and run the server
with `StartConnectors` of 1 or more: [Receive a connector's stream](../../docs/sdk/12-listeners.md#receive-a-connectors-stream)
has the steps.

## Clean up

Nothing to clean up: the sample changes nothing on the server.

## Read next

[13. Configuration](../../docs/sdk/13-configuration.md) and
[12. Listeners](../../docs/sdk/12-listeners.md#receive-a-connectors-stream) explain what this sample uses. The
[samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
