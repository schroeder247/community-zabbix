<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# GettingStarted

The whole program that [1. Your first program](../../docs/sdk/01-quickstart.md) builds step by step: it creates a host group and
a host with a trapper item, sends the item a value, reads the value back, shows a refusal's kind, and deletes what it created,
also when a step fails or you press Ctrl+C. It starts at `new ZabbixClient` and `new ZabbixWireClient`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server you may change, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL`, `ZABBIX_API_TOKEN` and
  `ZABBIX_SERVER` set as [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it)
  shows.

## Run it

```bash
dotnet run --project samples/GettingStarted
```

The chapter's program takes its three addresses as arguments, with the token in a file, and so does the sample: the frontend's
address, the token file, the trapper's address, and optionally a prefix for the two names it creates.

```bash
dotnet run --project samples/GettingStarted -- http://localhost:8080/ zabbix.token localhost:10051
```

With neither the variables nor the arguments, the program prints how to use it and creates nothing.

## Expected output

```text
Zabbix API 7.0.32
created gs-web-01 (12221)
host:   12221 gs-web-01
items:  app.requests
sent:   processed=1 failed=0
read:   42 at 2026-12-21 23:23:26Z
error:  Validation: hostgroup.create: Invalid params. Host group "Getting started" already exists.
deleted
```

The ids and the time are your server's. The `error:` line is part of the program: it creates the group a second time to show
what a refusal looks like. `sent:` can take ten seconds, the time the server needs to load the new item, and the program sends
again until the server takes the value.

## On the server

While the program runs, *Data collection > Hosts* shows the host `gs-web-01` in the group `Getting started`. When it ends, both
are gone: look at *Reports > Audit log* to see them created and deleted.

## Clean up

The program deletes the host and the group itself, on every path: success, a refused step, and Ctrl+C. Only a process that is
killed leaves them, and the next run then stops with `failed: Validation: … already exists` and exit code 1. Delete the host
`gs-web-01` and the group `Getting started` in the frontend, or run with a prefix as the fourth argument.

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[1. Your first program](../../docs/sdk/01-quickstart.md) explains what this sample uses, line by line. The
[samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
