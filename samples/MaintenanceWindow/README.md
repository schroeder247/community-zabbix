<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# MaintenanceWindow

Puts a host group in maintenance from now, for a number of hours, then lists the maintenance periods that are active. During the
maintenance Zabbix keeps collecting data and sends no problem notifications for the group's hosts. `--cleanup` deletes the
maintenances the sample created. It starts at `Maintenances.CreateAsync`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server you may change, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL` and `ZABBIX_API_TOKEN`
  set as [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.
- A host group to put in maintenance. The [ProvisionHosts](../ProvisionHosts/README.md) sample creates
  `SDK samples/Web servers`: `dotnet run --project samples/ProvisionHosts`.

## Run it

```bash
dotnet run --project samples/MaintenanceWindow -- "SDK samples/Web servers" 2
```

The arguments are the group's name and the hours, 2 when you leave them out. Without a group the program prints how to use it
and creates nothing: it never picks a group for you.

## Expected output

```text
created maintenance 27: SDK samples/Web servers until 2026-12-22 01:23:00Z
active:  Patching SDK samples/Web servers 2026-12-21 23:23:47 (until 2026-12-22 01:23:00Z)
```

The first line is the new maintenance, and an `active:` line follows for every maintenance that is active now, yours and any
other. A group the server doesn't have is one line, `The server at http://localhost:8080/ has no host group 'nogroup'.`, and the
exit code 1.

## On the server

*Data collection > Maintenance* lists the period, named `Patching <group> <time>`, with the description "Created by the
MaintenanceWindow sample." The maintenance keeps data collection on (`MaintenanceType` left at its default), so only problem
notifications stop. Under *Data collection > Hosts*, the group's hosts show a wrench once the server has applied it, within a
minute.

## Clean up

```bash
dotnet run --project samples/MaintenanceWindow -- --cleanup
```

```text
deleted: Patching SDK samples/Web servers 2026-12-21 23:23:47
1 maintenance(s) deleted
```

`--cleanup` deletes every maintenance that carries the sample's description, on any group, and no other.

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[Create and update objects](../../docs/sdk/02-api-client.md#create-and-update-objects) explains what this sample uses. The
[samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
