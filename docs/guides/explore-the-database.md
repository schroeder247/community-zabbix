<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Explore the Zabbix database

Some questions about a Zabbix server are about its data as a whole: which items fill the disk, which collect nothing, which triggers
never stop. This guide answers them from the server's database with Entity Framework Core (EF Core), in C# and in PowerShell, and
makes the resulting change through the API.

## Why do it this way

The API returns objects and values. It doesn't add them up across items: to find the busiest item of 50,000, you'd read every
item's history over HTTP and count it yourself. The database counts it where it is.

With EF Core, the question is a typed C# query that the compiler checks, and one assembly serves a program and a PowerShell session.

Use the API for everything else:

| You want to | Use |
| --- | --- |
| Read hosts, items, problems or one item's history | [The API client](../sdk/02-api-client.md). It applies the user's permissions, and the SDK follows its changes between versions |
| Change anything | The API, always. The server caches its configuration, numbers the rows itself, and writes the audit log |
| Total or rank across many items, or measure the tables | The database |

The tables aren't a public interface. Zabbix changes them between major versions, so expect to check your queries at each upgrade.
The database also has no notion of a Zabbix user's permissions: whoever may read a table reads every host's rows.

## How it works

```mermaid
flowchart LR
    code["Your program or<br/>PowerShell session"] -- "EF Core, read-only role" --> db[("Zabbix database")]
    db -- "item ids" --> code
    code -- "item.update" --> api["Zabbix API"]
    api --> db
```

Five facts about the tables carry most queries:

- `hosts` holds templates (`status` 3) beside hosts, and `items` holds discovery rules and prototypes (`flags` 1 and 2) beside items.
- A value is in the table of its item's type: `history` (decimals), `history_uint`, `history_str`, `history_text` or `history_log`.
- A time is whole seconds since 1970, in `clock`.
- History is indexed by item and then time. A query that starts at the items uses the index. One that asks for all
  rows since a time reads the whole table.
- Some columns hold secrets: a host's pre-shared key, an item's password, a macro's value.

## Before you start

You need the PostgreSQL database of a server you may query, such as the [lab server's](../start/lab.md), and the
[LabSetup](https://github.com/schroeder247/community-zabbix/tree/main/samples/LabSetup) sample's objects on it. Send a few values, so there is something to count:

```bash
dotnet run --project samples/LabSetup
dotnet run --project samples/SendValues
dotnet run --project samples/SendValues
```

Create a role that can read what the queries need and nothing more. The
[DatabaseExplorer sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/DatabaseExplorer) has the script. It
grants `hosts` and `items` column by column, refuses writes, and stops a query after 30 seconds:

```bash
docker exec -i zabbix-db psql -U zabbix -v password=reader zabbix < samples/DatabaseExplorer/create-reader.sql
export ZABBIX_DATABASE='Host=localhost;Database=zabbix;Username=zabbix_reader;Password=reader'
```

## Find the busiest items

```bash
dotnet add package Community.Zabbix.Sdk --prerelease
dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL
```

Map only the columns you read. EF Core then never asks for the others:

```csharp
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Community.Zabbix;
using Microsoft.EntityFrameworkCore;

await using var database = new HistoryDatabase(Environment.GetEnvironmentVariable("ZABBIX_DATABASE")!);
int since = (int)DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds();

var busiest = await database.Items
    .Where(item => item.Status == 0 && item.Flags != 1 && item.Flags != 2 && item.ValueType == 3)   // enabled, whole numbers
    .Where(item => item.Host.Status == 0)                                                           // not a template's
    .Select(item => new
    {
        Id = item.ItemId,
        Host = item.Host.Name,
        item.Key,
        Values = database.History.Count(row => row.ItemId == item.ItemId && row.Clock >= since),
    })
    .OrderByDescending(item => item.Values)
    .Take(100)
    .ToListAsync();

foreach (var item in busiest.Where(item => item.Values > 0))
    Console.WriteLine($"{item.Values,6}  {item.Host}: {item.Key}");

public sealed class HistoryDatabase(string connection) : DbContext
{
    public DbSet<ItemRow> Items => Set<ItemRow>();

    public DbSet<HistoryRow> History => Set<HistoryRow>();

    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.UseNpgsql(connection).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
}

[Table("hosts")]
public sealed class HostRow
{
    [Key, Column("hostid")] public long HostId { get; init; }
    [Column("host")] public string Name { get; init; } = "";
    [Column("status")] public int Status { get; init; }
}

[Table("items")]
public sealed class ItemRow
{
    [Key, Column("itemid")] public long ItemId { get; init; }
    [Column("hostid")] public long HostId { get; init; }
    public HostRow Host { get; init; } = null!;
    [Column("key_")] public string Key { get; init; } = "";
    [Column("value_type")] public int ValueType { get; init; }
    [Column("status")] public int Status { get; init; }
    [Column("flags")] public int Flags { get; init; }
}

[Table("history_uint"), Keyless]
public sealed class HistoryRow
{
    [Column("itemid")] public long ItemId { get; init; }
    [Column("clock")] public int Clock { get; init; }
}
```

### See it work

It prints the count of each item, the largest first:

```text
    23  Zabbix server: zabbix[queue,10m]
    23  Zabbix server: zabbix[queue]
   …
     4  sample-web-01: app.requests
   …
```

`Count` in the `Select` becomes a subquery that PostgreSQL runs once for each item, through the index. On a lab with 4.5 million
rows of history, the sample's version of this query, over all five history tables, took under two seconds.

The sample's own context goes further. Its rows have the SDK's typed ids and enums and `DateTimeOffset` times, and it also
finds silent items, noisy triggers and large tables.

## Change what you found through the API

An id from the database is the id the API knows. This keeps the busy lab items' values for seven days instead of 31:

```csharp
ZabbixItemId[] busy = [.. busiest.Where(item => item.Host.StartsWith("sample-", StringComparison.Ordinal) && item.Values > 0)
    .Select(item => new ZabbixItemId((ulong)item.Id))];

await zabbix.Items.Where(i => i.ItemId.In(busy)).UpdateAsync(i => i.History = TimeSpan.FromDays(7));
```

Here `zabbix` is a [`ZabbixClient`](../sdk/02-api-client.md). The API checks the change, writes it to the audit log, and the server
picks it up. An `UPDATE` of your own would do none of that.

## Explore from PowerShell

PowerShell can't write the query: a `Where` that runs in the database is a C# expression, and a script block isn't one. So keep the
queries in the assembly, and let PowerShell call them. The sample's script does that and returns objects:

```powershell
dotnet build samples/DatabaseExplorer
Import-Module Community.Zabbix                          # before the script, when you use both
$explore = './samples/DatabaseExplorer/Explore-ZabbixDatabase.ps1'

& $explore -Report Tables | Format-Table Table, Bytes, EstimatedRows
$busiest = & $explore -Report Busiest -Hours 1 -First 100
$busiest | Export-Csv busiest.csv
```

Each row carries its `ItemId`, so the module's commands take it from there:

```powershell
Connect-ZbxServer -Uri $env:ZABBIX_URL -ApiToken (ConvertTo-SecureString $env:ZABBIX_API_TOKEN -AsPlainText -Force)
$busy = $busiest | Where-Object { $_.HostName -like 'sample-*' -and $_.Values -gt 0 }
Set-ZbxItem -Id $busy.ItemId -History 7d -WhatIf
```

`-WhatIf` lists the items it would change. Leave it out to change them.

At the prompt, load the assembly yourself to try one question after another:

```powershell
Add-Type -Path ./samples/DatabaseExplorer/bin/Debug/net10.0/DatabaseExplorer.dll
$database = [DatabaseExplorer.ZabbixDatabase]::new($env:ZABBIX_DATABASE)
$query = $database.NoisiestTriggers([DateTimeOffset]::UtcNow.AddDays(-7))
$top = [System.Linq.Queryable]::Take($query, 10)                                        # part of the SQL
[Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions]::ToQueryString($top)   # the SQL, without running it
[System.Linq.Enumerable]::ToList($top)                                                  # runs it
$database.Dispose()
```

- End a query with `ToList`. When PowerShell enumerates a query itself, it leaves the reader open, and the next query on
  `$database` fails with "A command is already in progress".
- `Where-Object` and `Select-Object -First` work on rows that have already left the database. Put a limit in the query first.

## Look inside an agent's store

The SDK's own EF Core package keeps an agent's or a proxy's unsent values in a database too
([Stores](../sdk/09-stores.md#use-the-ef-core-store)). When values don't arrive, look at what waits:

```bash
dotnet run --project samples/DatabaseExplorer -- store ./agent.db
```

```powershell
./samples/DatabaseExplorer/Explore-ZabbixDatabase.ps1 -StoreFile ./agent.db -First 1000 | Group-Object Key -NoElement
```

```text
zbx_store_web_01_0b9d9f06: 6 value(s) wait, the next five:
  2026-12-22 18:32:38Z  web-01: lab.tick = 101
  2026-12-22 18:32:39Z  web-01: lab.tick = 102
  …
```

Read the file with a context of your own, as the sample does, and not through a second `ZabbixEntityFrameworkStore`. A store has one
consumer, and a second one would lease the values the agent is about to send.

## Before production

- **Query a replica** if you have one. The server writes to the same tables all the time.
- **Keep the time limit.** The role's `statement_timeout` ends a query that turns out to read a whole history table.
- **Expect partitions.** The size of a partitioned history table is in its partitions, or its chunks with TimescaleDB. `TableSizes`
  counts them with their table, except the chunks that TimescaleDB has compressed. Ask `hypertable_size('history')` for those.
- **Use the provider of your database.** The guide and the sample were run on PostgreSQL 16, with the tables of Zabbix 7.0, 7.4 and 8.0,
  and on TimescaleDB 2. MySQL has the same tables: on MySQL 8.4 with the package `MySql.EntityFrameworkCore` and `UseMySQL`, every query
  ran as it is except `TableSizes`, which asks PostgreSQL's catalog. There, read `table_name`, `data_length + index_length` and
  `table_rows` from `information_schema.tables`.

## Clean up

```bash
docker exec zabbix-db psql -U zabbix zabbix -c 'DROP OWNED BY zabbix_reader' -c 'DROP ROLE zabbix_reader'
dotnet run --project samples/LabSetup -- --cleanup
```

Next: [the API at scale](../sdk/04-api-at-scale.md), for changes to many objects.
