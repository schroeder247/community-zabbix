<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ProvisionHosts

Creates hosts from a CSV file: one line per host, as name,ip,group,template. A host that exists is left alone, a group that's missing is created, and a template must exist. Run it again after editing the file: it only adds what's new.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Create hosts from a CSV file, with their group, agent interface and template, skipping the ones that exist | `Hosts.CreateAsync`, `Hosts[name].ExistsAsync`, `Templates[name]` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`, and a CSV file as an argument |

## Run it

From the repository root:

```bash
export ZABBIX_URL=https://zabbix.example/
export ZABBIX_API_TOKEN=<your API token>
dotnet run --project samples/ProvisionHosts -- hosts.csv
```

A CSV file has one host per line, as `name,ip,group,template`. Lines that start with `#` are skipped:

```text
# name,ip,group,template
web-01,10.0.0.11,Web servers,Linux by Zabbix agent
web-02,10.0.0.12,Web servers,Linux by Zabbix agent
db-01,10.0.0.21,Databases,Linux by Zabbix agent
```

It prints `created`, `exists` or `skipped` for each line. Run it again after you add lines: hosts that exist are left as they are.

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[Create and update objects](../../docs/sdk/02-api-client.md#create-and-update-objects) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
