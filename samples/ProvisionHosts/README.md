<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ProvisionHosts

Creates hosts from a CSV file, one line per host as `name,ip,group,template`: a host that exists is left alone, a group that's
missing is created, and a line whose template the server doesn't have is skipped, so you can run it again after you add lines.
`--cleanup` deletes the file's hosts. It starts at `Hosts.ByName(name).ExistsAsync`, `Templates.GetByNameAsync(name)` and
`Hosts.CreateAsync`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server you may change, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL` and `ZABBIX_API_TOKEN`
  set as [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.

## Run it

```bash
dotnet run --project samples/ProvisionHosts
```

Without an argument the program reads the sample's own file, `samples/ProvisionHosts/hosts.csv`, whose names are the sample's:

```text
# name,ip,group,template
sample-app-01,10.0.0.11,SDK samples/Web servers,Linux by Zabbix agent
sample-app-02,10.0.0.12,SDK samples/Web servers,Linux by Zabbix agent
sample-db-01,10.0.0.21,SDK samples/Databases,Linux by Zabbix agent
```

Lines that start with `#` are skipped. `Linux by Zabbix agent` is one of the templates a new server has. For a file of your own,
name it: `dotnet run --project samples/ProvisionHosts -- my-hosts.csv`.

## Expected output

```text
created: sample-app-01 (12222) in SDK samples/Web servers, with Linux by Zabbix agent
created: sample-app-02 (12223) in SDK samples/Web servers, with Linux by Zabbix agent
created: sample-db-01 (12224) in SDK samples/Databases, with Linux by Zabbix agent
3 created, 0 existing, 0 skipped at http://localhost:8080/
```

A second run changes nothing:

```text
exists:  sample-app-01
exists:  sample-app-02
exists:  sample-db-01
0 created, 3 existing, 0 skipped at http://localhost:8080/
```

A line that can't become a host is `skipped:` with the reason: fewer than four fields, an address that isn't one, a template the
server doesn't have, or the server's own refusal. The other lines still get their turn, and the exit code is 1.

## On the server

*Data collection > Hosts* shows the three hosts, each with an agent interface at its address and the template linked. No agent
answers at those addresses, so after a few minutes each host's availability turns red and the template raises "Zabbix agent is
not available". The [MaintenanceWindow](../MaintenanceWindow/README.md) sample silences that for a group.

## Clean up

```bash
dotnet run --project samples/ProvisionHosts -- --cleanup
```

```text
deleted: sample-app-01
deleted: sample-app-02
deleted: sample-db-01
deleted: host group SDK samples/Web servers
deleted: host group SDK samples/Databases
3 host(s) deleted at http://localhost:8080/
```

`--cleanup` deletes the hosts the file names, then each group the file names that holds no host any more. With a file of your
own, `-- --cleanup my-hosts.csv`: a group that still holds other hosts is kept, and an empty one is deleted even if it was there
before, so don't name a group you want to keep empty. A group the server won't delete, such as one a maintenance period of the
[MaintenanceWindow](../MaintenanceWindow/README.md) sample still names, is kept too, with the server's reason: delete the
maintenance period and run `--cleanup` again.

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[Create and update objects](../../docs/sdk/02-api-client.md#create-and-update-objects) explains what this sample uses. The
[samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
