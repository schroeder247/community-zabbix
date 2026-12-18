<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# MaintenanceWindow

Puts a host group in maintenance now, for a number of hours, then lists the maintenance periods that are active. During the maintenance, Zabbix keeps collecting data but sends no problem notifications for the group's hosts.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Put a host group in maintenance for a few hours, and list the active maintenance periods | `Maintenances.CreateAsync` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; a group name and hours as arguments |

## Run it

From the repository root:

```bash
export ZABBIX_URL=https://zabbix.example/
export ZABBIX_API_TOKEN=<your API token>
dotnet run --project samples/MaintenanceWindow -- "Linux servers" 2
```

It prints the new maintenance's id, then every maintenance period that is active now. The maintenance keeps data
collection on (`MaintenanceType` left at its default), so only problem notifications stop. Delete it in the frontend, or
with `zabbix.Maintenances.DeleteAsync(id)`, when the work is done.

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[Create and update objects](../../docs/sdk/02-api-client.md#create-and-update-objects) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
