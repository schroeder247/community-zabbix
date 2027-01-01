<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# QueryApi

Reads through the JSON-RPC API and changes nothing: it prints the API's version, every host by name, and ten of the latest
values of the server's own host. It starts at `new ZabbixClient`, and behind an HTTP proxy at `ZabbixClient.CreateBuilder` with
`WithProxy`, which keeps the SDK's own handler settings.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL` and `ZABBIX_API_TOKEN` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows. Behind an HTTP
  proxy, set `ZABBIX_HTTP_PROXY` to its address too.

## Run it

```bash
dotnet run --project samples/QueryApi
```

Without `ZABBIX_URL` or `ZABBIX_API_TOKEN`, the program prints how to use it.

## Expected output

On the lab, after the [LabSetup](../LabSetup/README.md) sample ran:

```text
Connected to http://localhost:8080/: Zabbix API 7.0.32
8 host(s):
  sample-branch-01
  sample-dmz-01
  sample-orders-01
  sample-passive-01
  sample-push-01
  sample-web-01
  sample-worker-01
  Zabbix server
The latest values of Zabbix server, ten at most:
  zabbix[wcache,values,float] = 0.9823588311461563
  zabbix[wcache,values,str] = 0.03330018408122645
  zabbix[wcache,values,log] = 0
  …
```

A new server lists `Zabbix server` alone. A server without that host shows the values of its first host instead.

## On the server

Nothing changes. The same values are under *Monitoring > Latest data*, for the host `Zabbix server`.

## Clean up

Nothing to clean up: the sample only reads.

## Read next

[2. The API client](../../docs/sdk/02-api-client.md) explains what this sample uses. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
