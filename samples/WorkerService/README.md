<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# WorkerService

A worker service with two named API clients and a hosted active agent, each bound from `appsettings.json`. A background service
reads the hosts through the client named `prod`, and the agent answers a key of its own and the keys of the runtime's meter,
which the file's `Metrics` section enables for it. It starts at `services.AddZabbixClients`, `AddZabbixAgents` and
`AddZabbixActiveAgent`. Given an OpenTelemetry collector, it exports the SDK's traces and metrics over OTLP.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_API_TOKEN` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.
- On the server, a host `sample-worker-01` with two items of type *Zabbix agent (active)*, `app.version` and
  `dotnet.process.cpu.count`. The [LabSetup](../LabSetup/README.md) sample creates them:
  `dotnet run --project samples/LabSetup`.

## Run it

```bash
export Zabbix__Clients__prod__ApiToken="$ZABBIX_API_TOKEN"
dotnet run --project samples/WorkerService
```

In PowerShell the first line is `$env:Zabbix__Clients__prod__ApiToken = $env:ZABBIX_API_TOKEN`. The token is the one setting no
file holds. Without it the program prints these two commands and stops with exit code 2.

`dotnet run` starts the program in the Development environment, which `Properties/launchSettings.json` sets, so
`appsettings.Development.json` is read over `appsettings.json`. The first file holds the lab's addresses and the second the
shape of a production file, whose names (`zbx-server-01`, `zabbix.example`) stand for yours. For a server of your own, change
the addresses in `appsettings.Development.json`, or set the same keys in the environment. Ctrl+C stops the worker.

### With a collector

`collector.yaml` configures an OpenTelemetry collector that prints what it receives. Start it in a container, and name it to the
worker with the standard variables:

```bash
docker run --rm -d --name otel-collector -p 127.0.0.1:4317:4317 \
  -v "$PWD/samples/WorkerService/collector.yaml:/etc/otelcol/config.yaml:ro" otel/opentelemetry-collector:0.167.0
export OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317
export OTEL_SERVICE_NAME=worker-service
export OTEL_METRIC_EXPORT_INTERVAL=10000      # milliseconds; a minute unless you set it
dotnet run --project samples/WorkerService
docker logs -f otel-collector                 # in another terminal
```

Without `OTEL_EXPORTER_OTLP_ENDPOINT` the worker exports nothing.

## Expected output

```text
info: Community.Zabbix.Hosting.ZabbixActiveAgentDestination[3200]
      Active agent worker received 2 item(s), revision 819
info: Inventory[950391400]
      11 hosts at http://localhost:8080/
```

The first line is the agent's: the server gave it the two items of `sample-worker-01`. The second is the background service's,
with the number of hosts the token's user may read. An agent whose host the server doesn't have logs event 3201 every few
seconds instead, a refused request for its checks.

The collector's log names the spans, such as `host.get` for the API call and `active checks` for the agent's request, and the
metrics, such as `rpc.client.call.duration` and `zabbix.agent.exchange.duration`.
[Find a source or meter](../../docs/sdk/15-telemetry.md#find-a-source-or-meter) lists them all.

## On the server

*Monitoring > Latest data* shows two values for `sample-worker-01` within a minute: `app.version`, which the program's `AddItem`
answers, and `dotnet.process.cpu.count`, an instrument of the runtime's meter.

## Clean up

The values stay in the items' history. `dotnet run --project samples/LabSetup -- --cleanup` deletes the host with its history.
`docker stop otel-collector` stops the collector and removes its container, and
`unset OTEL_EXPORTER_OTLP_ENDPOINT OTEL_SERVICE_NAME OTEL_METRIC_EXPORT_INTERVAL` ends the export.

## Read next

[13. Configuration](../../docs/sdk/13-configuration.md) explains what this sample uses, and
[15. Telemetry](../../docs/sdk/15-telemetry.md) the export. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
