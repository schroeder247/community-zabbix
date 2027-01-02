// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Data.Common;
using System.Globalization;
using DatabaseExplorer;
using Microsoft.EntityFrameworkCore;

// Asks a Zabbix server's database what the API has no method for, through EF Core. It only reads.
const string Usage = """
    Usage: dotnet run --project samples/DatabaseExplorer [-- <report> [<hours>] | store <file>]

      tables              The largest tables.
      busiest [<hours>]   The items that stored the most values in the last hours (1).
      silent [<hours>]    The enabled items that stored nothing in the last hours (1).
      noisiest [<hours>]  The triggers that started the most problems in the last hours (168).
      store <file>        The values that wait in the SQLite file of an agent's or a proxy's store.

    Without a report, the program prints the first four. Set ZABBIX_DATABASE to the database's connection string, such as
    Host=localhost;Database=zabbix;Username=zabbix_reader;Password=…
    """;

string? connection = Environment.GetEnvironmentVariable("ZABBIX_DATABASE");
double? hours = args is [_, { } given]
    && double.TryParse(given, CultureInfo.InvariantCulture, out double parsed)
    && parsed > 0
    ? parsed
    : null;
bool understood = args switch
{
    [] or ["tables" or "busiest" or "silent" or "noisiest"] => connection is not null,
    ["busiest" or "silent" or "noisiest", _] => connection is not null && hours is not null,
    ["store", _] => true,
    _ => false,
};
if (!understood)
{
    await Console.Error.WriteLineAsync(Usage);
    return 2;
}

try
{
    if (args is ["store", { } file])
    {
        await PrintStoreAsync(file);
        return 0;
    }

    await using var database = new ZabbixDatabase(connection!);
    string report = args is [{ } named, ..] ? named : "all";
    if (report is "tables" or "all")
        await PrintTablesAsync(database);
    if (report is "busiest" or "all")
        await PrintBusiestAsync(database, hours ?? 1);
    if (report is "silent" or "all")
        await PrintSilentAsync(database, hours ?? 1);
    if (report is "noisiest" or "all")
        await PrintNoisiestAsync(database, hours ?? 168);
    return 0;
}
catch (Exception failure)
    when (failure is DbException or InvalidOperationException { InnerException: DbException })
{
    // The database can't be reached, or it refused the query: a role without a grant, or the
    // statement timeout.
    await Console.Error.WriteLineAsync(
        $"failed: {(failure as DbException ?? failure.InnerException!).Message}");
    return 1;
}

static async Task PrintTablesAsync(ZabbixDatabase database)
{
    Console.WriteLine("The largest tables:");
    await foreach (TableSize table in database.TableSizes().Take(5).AsAsyncEnumerable())
    {
        Console.WriteLine(
            $"  {table.Table,-24} {table.Bytes / 1048576.0,10:N1} MB  about {table.EstimatedRows:N0} rows");
    }
}

static async Task PrintBusiestAsync(ZabbixDatabase database, double hours)
{
    Console.WriteLine($"The items that stored the most values in {hours} h:");
    await foreach (ItemVolume item in database.BusiestItems(DateTimeOffset.UtcNow.AddHours(-hours))
        .Take(5)
        .AsAsyncEnumerable())
    {
        Console.WriteLine(
            $"  {item.Values,8:N0}  {item.HostName}: {item.Key} (every {item.Delay})");
    }
}

static async Task PrintSilentAsync(ZabbixDatabase database, double hours)
{
    // The same query answers both: the count runs in the database, and so does the grouping.
    IQueryable<ItemVolume> silent = database.SilentItems(DateTimeOffset.UtcNow.AddHours(-hours));
    Console.WriteLine(
        $"The hosts with the most items that stored nothing in {hours} h, of {await silent.CountAsync()} items:");
    await foreach (var host in silent
        .GroupBy(item => item.HostName)
        .Select(items => new { Name = items.Key, Count = items.Count() })
        .OrderByDescending(host => host.Count)
        .ThenBy(host => host.Name)
        .Take(5)
        .AsAsyncEnumerable())
    {
        Console.WriteLine($"  {host.Count,8:N0}  {host.Name}");
    }
}

static async Task PrintNoisiestAsync(ZabbixDatabase database, double hours)
{
    Console.WriteLine($"The triggers that started the most problems in {hours} h:");
    DateTimeOffset since = DateTimeOffset.UtcNow.AddHours(-hours);
    await foreach (TriggerNoise trigger in database.NoisiestTriggers(since)
        .Take(5)
        .AsAsyncEnumerable())
    {
        Console.WriteLine(
            $"  {trigger.Problems,8:N0}  {trigger.HostName}: {trigger.Name} ({trigger.Severity}, last {trigger.LastProblem:u})");
    }
}

static async Task PrintStoreAsync(string file)
{
    await using var store = new StoreFile(file);
    foreach (string table in await store.Tables().ToListAsync())
    {
        Console.WriteLine(
            $"{table}: {await store.Waiting(table).CountAsync()} value(s) wait, the next five:");
        await foreach (StoredValue value in store.Waiting(table).Take(5).AsAsyncEnumerable())
            Console.WriteLine($"  {value.Clock:u}  {value.HostName}: {value.Key} = {value.Value}");
    }
}
