<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# DatabaseExplorer

Reads a Zabbix server's own PostgreSQL database through EF Core, for what the API has no method for: the largest tables, the
items that store the most, the items that store nothing, and the noisiest triggers. It also shows the values that wait in the
SQLite file of an agent's store. `Program.cs` prints them, and `Explore-ZabbixDatabase.ps1` returns them as objects in PowerShell,
from the same assembly. The queries start at `ZabbixDatabase`, an EF Core `DbContext`. Nothing is written.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root. The script needs
  PowerShell 7.6 or later.
- A Zabbix server's PostgreSQL database that this machine reaches, such as the [lab's](../../docs/start/lab.md), at
  `localhost:5432`. The sample was run on the databases of Zabbix 7.0, 7.4 and 8.0. For MySQL, change the provider and the query
  of `TableSizes`, which asks PostgreSQL's own catalog.
- A role that may only read. `create-reader.sql` creates `zabbix_reader`, which can read the columns the sample maps and none of
  the secrets beside them:

  ```bash
  docker exec -i zabbix-db psql -U zabbix -v password=reader zabbix < samples/DatabaseExplorer/create-reader.sql
  export ZABBIX_DATABASE='Host=localhost;Database=zabbix;Username=zabbix_reader;Password=reader'
  ```

  Without Docker, as in a codespace, run the file with `psql -h localhost` instead.

## Run it

```bash
dotnet run --project samples/DatabaseExplorer                            # every report
dotnet run --project samples/DatabaseExplorer -- busiest 24              # one report, over 24 hours
dotnet run --project samples/DatabaseExplorer -- store ./agent.db        # a store's file
```

In PowerShell, after the program was built once:

```powershell
$explore = './samples/DatabaseExplorer/Explore-ZabbixDatabase.ps1'
& $explore -Report Busiest -Hours 24 -First 20 | Format-Table Values, HostName, Key, Delay
& $explore -Report Silent -First 500 | Group-Object HostName -NoElement
& $explore -StoreFile ./agent.db
```

To pipe the ids to the module `Community.Zabbix`, import the module before the script runs. In the other order, the script's copy
of the SDK's assemblies is loaded first, and `Import-Module` fails until you start a new session.

## Expected output

On the lab, some minutes after the [LabSetup](../LabSetup/README.md) and [SendValues](../SendValues/README.md) samples ran:

```text
The largest tables:
  items                          13.9 MB  about 18,390 rows
  changelog                       8.5 MB  about 115 rows
  valuemap_mapping                4.8 MB  about 34,719 rows
  item_preproc                    3.6 MB  about 23,789 rows
  triggers                        3.5 MB  about 6,882 rows
The items that stored the most values in 1 h:
        12  Zabbix server: zabbix[process,trapper,avg,busy] (every 1m)
        12  Zabbix server: zabbix[process,unreachable poller,avg,busy] (every 1m)
        …
The hosts with the most items that stored nothing in 1 h, of 61 items:
        49  Zabbix server
         4  sample-orders-01
         …
The triggers that started the most problems in 168 h:
         1  sample-web-01: Many requests on sample-web-01 (High, last 2026-12-22 18:28:27Z)
         …
```

A server that has run for a while has its history tables at the top. A database that can't be reached, or that refuses a query,
ends the program with the database's own message and exit code 1.

## On the server

Nothing changes: the role is refused every write, and the program saves nothing.

## Clean up

Remove the role:

```bash
docker exec zabbix-db psql -U zabbix zabbix -c 'DROP OWNED BY zabbix_reader' -c 'DROP ROLE zabbix_reader'
```

## Read next

[Explore the Zabbix database](../../docs/guides/explore-the-database.md) explains when to read the database and when the API, and
builds a query from the start. [9. Stores](../../docs/sdk/09-stores.md) explains the store's file. The [samples](../README.md)
list the others.

Provided "as is", without warranty of any kind: use at your own risk.
