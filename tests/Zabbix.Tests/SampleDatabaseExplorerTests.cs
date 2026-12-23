// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;
using Community.Zabbix.Storage.EntityFrameworkCore;
using DatabaseExplorer;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Community.Zabbix.Tests;

/// <summary>
/// The DatabaseExplorer sample (samples/DatabaseExplorer): its queries over a SQLite database with the tables its model maps
/// and rows of the test's, the PostgreSQL it writes, which reads only what create-reader.sql grants, and a store's file read
/// back. No test needs a Zabbix database.
/// </summary>
public sealed class SampleDatabaseExplorerTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_busiest_items_are_counted_in_the_table_of_their_type_since_the_time_asked()
    {
        await using SqliteConnection connection = await SeedAsync();
        await using ZabbixDatabase database = Open(connection);

        List<ItemVolume> busiest = await database.BusiestItems(Noon).ToListAsync(Cancel);

        // app.old's values are all older; the disabled item, the unkept one, the rule, the prototype and the template's
        // item aren't collected, so they aren't listed.
        Assert.Equal([("web.requests", 3), ("web.version", 1), ("app.old", 0)], busiest.Select(item => (item.Key, item.Values)));
        Assert.Equal(new ZabbixItemId(101), busiest[0].ItemId);
        Assert.Equal("web-01", busiest[0].HostName);
        Assert.Equal(ZabbixItemValueType.Unsigned, busiest[0].ValueType);
    }

    [Fact]
    public async Task The_silent_items_are_the_ones_that_stored_nothing()
    {
        await using SqliteConnection connection = await SeedAsync();
        await using ZabbixDatabase database = Open(connection);

        Assert.Equal(["app.old"], await database.SilentItems(Noon).Select(item => item.Key).ToListAsync(Cancel));
    }

    [Fact]
    public async Task The_noisiest_triggers_count_the_problems_that_started_and_not_their_recovery()
    {
        await using SqliteConnection connection = await SeedAsync();
        await using ZabbixDatabase database = Open(connection);

        List<TriggerNoise> noisiest = await database.NoisiestTriggers(Noon).ToListAsync(Cancel);

        TriggerNoise first = noisiest[0];
        Assert.Equal((new ZabbixTriggerId(501), "web-01", "Too many requests", ZabbixSeverity.High, 2), (first.TriggerId, first.HostName, first.Name, first.Severity, first.Problems));
        Assert.Equal(Noon.AddMinutes(3), first.LastProblem);
        Assert.Equal([2, 1], noisiest.Select(trigger => trigger.Problems));
    }

    [Fact]
    public async Task Nothing_is_saved()
    {
        await using SqliteConnection connection = await SeedAsync();
        await using ZabbixDatabase database = Open(connection);

        await Assert.ThrowsAsync<InvalidOperationException>(() => database.SaveChangesAsync(Cancel));
        Assert.Throws<InvalidOperationException>(() => database.SaveChanges());
    }

    /// <summary>The reader's role has a grant for each column the model maps, and for no other column of hosts and items.</summary>
    [Fact]
    public async Task The_reader_role_is_granted_exactly_what_the_model_maps()
    {
        string grants = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "create-reader.sql"), Cancel);
        await using var database = new ZabbixDatabase("Host=nowhere.example");
        foreach (var table in database.Model.GetEntityTypes().GroupBy(type => type.GetTableName()!))
        {
            Match byColumn = Regex.Match(grants, $@"GRANT SELECT \((?<columns>[^)]+)\) ON {table.Key} ", RegexOptions.None, TimeSpan.FromSeconds(1));
            if (byColumn.Success)
                Assert.Equal(table.Single().GetProperties().Select(property => property.GetColumnName()).Order(StringComparer.Ordinal), byColumn.Groups["columns"].Value.Split(", ").Order(StringComparer.Ordinal));
            else
                Assert.Matches($@"GRANT SELECT ON [^;]*\b{table.Key}\b", grants);
        }
    }

    [Fact]
    public async Task Every_report_translates_to_PostgreSQL()
    {
        await using var database = new ZabbixDatabase("Host=nowhere.example");

        Assert.Contains("pg_total_relation_size", database.TableSizes().Take(5).ToQueryString(), StringComparison.Ordinal);
        Assert.Contains("history_uint", database.BusiestItems(Noon).Take(5).ToQueryString(), StringComparison.Ordinal);
        Assert.Contains("history_uint", database.SilentItems(Noon).Take(5).ToQueryString(), StringComparison.Ordinal);
        Assert.Contains("GROUP BY", database.NoisiestTriggers(Noon).Take(5).ToQueryString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_store_s_file_shows_the_values_that_wait_in_it()
    {
        string file = Path.Combine(Path.GetTempPath(), $"zbx-explorer-{Guid.NewGuid():N}.db");
        try
        {
            await using (var store = new ZabbixEntityFrameworkStore<ZabbixValue>(db => db.UseSqlite($"Data Source={file};Pooling=False"), new ZabbixStorePolicy<ZabbixValue> { Name = "web-01" }))
            {
                await store.WriteAsync(new ZabbixValue("web-01", "app.requests", 41, Noon), Cancel);
                await store.WriteAsync(new ZabbixValue("web-01", "app.requests", 42, Noon.AddMilliseconds(1500)), Cancel);
            }

            await using var explorer = new StoreFile(file);
            string table = Assert.Single(await explorer.Tables().ToListAsync(Cancel));
            List<StoredValue> waiting = await explorer.Waiting(table).ToListAsync(Cancel);

            Assert.Equal(["41", "42"], waiting.Select(value => value.Value));
            Assert.Equal(("web-01", "app.requests", Noon.AddMilliseconds(1500)), (waiting[1].HostName, waiting[1].Key, waiting[1].Clock));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    private static ZabbixDatabase Open(SqliteConnection connection)
        => new(new DbContextOptionsBuilder<ZabbixDatabase>().UseSqlite(connection).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The rows are the test's own, and the one value put in is a number.")]
    private static async Task<SqliteConnection> SeedAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Cancel);
        await using ZabbixDatabase database = Open(connection);
        await database.Database.EnsureCreatedAsync(Cancel);
        long noon = Noon.ToUnixTimeSeconds();
        await using SqliteCommand seed = connection.CreateCommand();
        seed.CommandText = $"""
            INSERT INTO hosts (hostid, host, status, flags) VALUES (1, 'web-01', 0, 0), (2, 'Template Web', 3, 0), (3, 'web-02', 1, 0);
            INSERT INTO items (itemid, hostid, key_, delay, history, value_type, status, flags) VALUES
              (101, 1, 'web.requests', '10s', '31d', 3, 0, 0), (102, 1, 'web.version', '1h', '31d', 1, 0, 4), (103, 1, 'app.old', '1m', '31d', 0, 0, 0),
              (104, 1, 'app.disabled', '1m', '31d', 3, 1, 0), (105, 1, 'app.unkept', '1m', '0', 3, 0, 0), (106, 1, 'app.rule', '1h', '31d', 4, 0, 1),
              (107, 1, 'app.prototype', '1m', '31d', 3, 0, 2), (108, 2, 'web.requests', '10s', '31d', 3, 0, 0), (109, 3, 'web.requests', '10s', '31d', 3, 0, 0);
            INSERT INTO history_uint (itemid, clock, ns) VALUES (101, {noon - 1}, 0), (101, {noon}, 0), (101, {noon}, 5), (101, {noon + 10}, 0);
            INSERT INTO history_str (itemid, clock, ns) VALUES (102, {noon + 60}, 0);
            INSERT INTO history (itemid, clock, ns) VALUES (103, {noon - 3600}, 0);
            INSERT INTO triggers (triggerid, description, priority) VALUES (501, 'Too many requests', 4), (502, 'Old version', 1);
            INSERT INTO functions (functionid, triggerid, itemid) VALUES (1, 501, 101), (2, 502, 102);
            INSERT INTO events (eventid, source, object, objectid, clock, value) VALUES
              (1, 0, 0, 501, {noon - 60}, 1), (2, 0, 0, 501, {noon + 60}, 1), (3, 0, 0, 501, {noon + 120}, 0), (4, 0, 0, 501, {noon + 180}, 1),
              (5, 0, 0, 502, {noon + 60}, 1), (6, 3, 0, 502, {noon + 60}, 1);
            """;
        await seed.ExecuteNonQueryAsync(Cancel);
        return connection;
    }
}
