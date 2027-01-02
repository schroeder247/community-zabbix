// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DatabaseExplorer;

/// <summary>
/// A Zabbix server's PostgreSQL database, to read. Each question is a method that returns a query:
/// nothing runs until the query is enumerated, and what you add to it first (<c>Where</c>,
/// <c>Take</c>) runs in the database.
/// </summary>
/// <remarks>
/// It never writes. The server keeps its configuration in a cache of its own and hands out ids
/// itself, so a change belongs to the API, which also checks and audits it.
/// </remarks>
public sealed class ZabbixDatabase(DbContextOptions<ZabbixDatabase> options) : DbContext(options)
{
    /// <summary>Opens nothing yet: the first query connects.</summary>
    /// <param name="connectionString">Npgsql's connection string.</param>
    public ZabbixDatabase(string connectionString)
        : this(new DbContextOptionsBuilder<ZabbixDatabase>()
            .UseNpgsql(connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .Options)
    {
    }

    public DbSet<HostRow> Hosts => Set<HostRow>();

    public DbSet<ItemRow> Items => Set<ItemRow>();

    public DbSet<TriggerRow> Triggers => Set<TriggerRow>();

    public DbSet<FunctionRow> Functions => Set<FunctionRow>();

    public DbSet<EventRow> Events => Set<EventRow>();

    // One history table for each type of value.
    private DbSet<HistoryRow> Floats => Set<HistoryRow>("history");

    private DbSet<HistoryRow> Unsigned => Set<HistoryRow>("history_uint");

    private DbSet<HistoryRow> Characters => Set<HistoryRow>("history_str");

    private DbSet<HistoryRow> Texts => Set<HistoryRow>("history_text");

    private DbSet<HistoryRow> Logs => Set<HistoryRow>("history_log");

    /// <summary>The database's tables, the largest first.</summary>
    /// <remarks>
    /// A partitioned table keeps its rows in the tables that inherit from it, and so does a
    /// TimescaleDB hypertable, whose chunks are in a schema of their own: each table counts those
    /// with it. What TimescaleDB has compressed is in tables only its own catalog connects, so ask
    /// <c>hypertable_size</c> for that.
    /// </remarks>
    public IQueryable<TableSize> TableSizes()
        => Database.SqlQuery<TableSize>($"""
            SELECT t.relname AS "Table",
                (pg_total_relation_size(t.oid) + coalesce(sum(pg_total_relation_size(p.oid)), 0))::bigint AS "Bytes",
                (greatest(t.reltuples, 0) + coalesce(sum(greatest(p.reltuples, 0)), 0))::bigint AS "EstimatedRows"
            FROM pg_class t LEFT JOIN pg_inherits i ON i.inhparent = t.oid LEFT JOIN pg_class p ON p.oid = i.inhrelid
            WHERE t.relkind IN ('r', 'p') AND NOT t.relispartition AND t.relnamespace = 'public'::regnamespace
            GROUP BY t.oid, t.relname, t.reltuples
            """)
            .OrderByDescending(table => table.Bytes);

    /// <summary>The items that stored the most values since a time.</summary>
    /// <remarks>
    /// History is keyed by item and then time, with no index on time alone. So the query starts at
    /// the items and looks each one up, in the one table its type of value is in. "All rows since"
    /// would read whole tables instead.
    /// </remarks>
    public IQueryable<ItemVolume> BusiestItems(DateTimeOffset since)
        => ItemVolumes(since).OrderByDescending(item => item.Values).ThenBy(item => item.ItemId);

    /// <summary>
    /// The enabled items of enabled hosts that should have stored values since a time, and stored
    /// none.
    /// </summary>
    public IQueryable<ItemVolume> SilentItems(DateTimeOffset since)
        => ItemVolumes(since)
            .Where(item => item.Values == 0)
            .OrderBy(item => item.HostName)
            .ThenBy(item => item.Key);

    /// <summary>The triggers that started the most problems since a time.</summary>
    public IQueryable<TriggerNoise> NoisiestTriggers(DateTimeOffset since)
        => Events
            .Where(row => row.Source == ZabbixEventSource.Triggers
                && row.ObjectKind == ZabbixEventObject.Trigger
                && row.Value == 1
                && row.Clock >= since)
            .GroupBy(row => row.ObjectId)
            .Select(problems => new
            {
                TriggerId = problems.Key,
                Count = problems.Count(),
                Last = problems.Max(row => row.Clock),
            })
            .Join(
                Triggers,
                noise => noise.TriggerId,
                trigger => (ulong)trigger.TriggerId,
                (noise, trigger) => new TriggerNoise
                {
                    TriggerId = trigger.TriggerId,
                    HostName = Functions.Where(function => function.TriggerId == trigger.TriggerId)
                        .Min(function => function.Item.Host.HostName),
                    Name = trigger.Name,
                    Severity = trigger.Severity,
                    Problems = noise.Count,
                    LastProblem = noise.Last,
                })
            .OrderByDescending(trigger => trigger.Problems)
            .ThenByDescending(trigger => trigger.LastProblem);

    // Binary and JSON values are left out: few items have them, and the JSON table is only in
    // Zabbix 8.0.
    private IQueryable<ItemVolume> ItemVolumes(DateTimeOffset since)
        => Items
            .Where(item => item.Status == ZabbixItemStatus.Active
                && item.Host.Status == ZabbixHostStatus.Enabled
                && item.HistoryPeriod != "0")
            .Where(item => ((item.Discovery | item.Host.Discovery)
                & (DiscoveryRole.Rule | DiscoveryRole.Prototype)) == 0)
            .Where(item => item.ValueType <= ZabbixItemValueType.Text)
            .Select(item => new ItemVolume
            {
                ItemId = item.ItemId,
                HostName = item.Host.HostName,
                Key = item.Key,
                Delay = item.Delay,
                ValueType = item.ValueType,
                Values = item.ValueType == ZabbixItemValueType.Float
                    ? Floats.Count(row => row.ItemId == item.ItemId && row.Clock >= since)
                    : item.ValueType == ZabbixItemValueType.Unsigned
                    ? Unsigned.Count(row => row.ItemId == item.ItemId && row.Clock >= since)
                    : item.ValueType == ZabbixItemValueType.Character
                    ? Characters.Count(row => row.ItemId == item.ItemId && row.Clock >= since)
                    : item.ValueType == ZabbixItemValueType.Text
                    ? Texts.Count(row => row.ItemId == item.ItemId && row.Clock >= since)
                    : Logs.Count(row => row.ItemId == item.ItemId && row.Clock >= since),
            });

    public override int SaveChanges(bool acceptAllChangesOnSuccess) => throw ReadOnly();

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
        => throw ReadOnly();

    private static InvalidOperationException ReadOnly()
        => new("The Zabbix database is only read here. Change a Zabbix object through the API.");

    // An id is a bigint and a time is whole seconds since 1970 in every Zabbix table.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<ulong>().HaveConversion<long>();
        configurationBuilder.Properties<ZabbixHostId>().HaveConversion<IdConverter<ZabbixHostId>>();
        configurationBuilder.Properties<ZabbixItemId>().HaveConversion<IdConverter<ZabbixItemId>>();
        configurationBuilder.Properties<ZabbixTriggerId>()
            .HaveConversion<IdConverter<ZabbixTriggerId>>();
        configurationBuilder.Properties<ZabbixEventId>()
            .HaveConversion<IdConverter<ZabbixEventId>>();
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UnixSecondsConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HostRow>(host =>
        {
            host.ToTable("hosts").HasKey(row => row.HostId);
            host.Property(row => row.HostId).HasColumnName("hostid");
            host.Property(row => row.HostName).HasColumnName("host");
            host.Property(row => row.Status).HasColumnName("status");
            host.Property(row => row.Discovery).HasColumnName("flags");
        });
        modelBuilder.Entity<ItemRow>(item =>
        {
            item.ToTable("items").HasKey(row => row.ItemId);
            item.Property(row => row.ItemId).HasColumnName("itemid");
            item.Property(row => row.HostId).HasColumnName("hostid");
            item.Property(row => row.Key).HasColumnName("key_");
            item.Property(row => row.Delay).HasColumnName("delay");
            item.Property(row => row.HistoryPeriod).HasColumnName("history");
            item.Property(row => row.ValueType).HasColumnName("value_type");
            item.Property(row => row.Status).HasColumnName("status");
            item.Property(row => row.Discovery).HasColumnName("flags");
            item
                .HasOne(row => row.Host)
                .WithMany()
                .HasForeignKey(row => row.HostId);
        });
        modelBuilder.Entity<TriggerRow>(trigger =>
        {
            trigger.ToTable("triggers").HasKey(row => row.TriggerId);
            trigger.Property(row => row.TriggerId).HasColumnName("triggerid");
            trigger.Property(row => row.Name).HasColumnName("description");
            trigger.Property(row => row.Severity).HasColumnName("priority");
        });
        modelBuilder.Entity<FunctionRow>(function =>
        {
            function.ToTable("functions").HasKey(row => row.FunctionId);
            function.Property(row => row.FunctionId).HasColumnName("functionid");
            function.Property(row => row.TriggerId).HasColumnName("triggerid");
            function.Property(row => row.ItemId).HasColumnName("itemid");
            function
                .HasOne(row => row.Item)
                .WithMany()
                .HasForeignKey(row => row.ItemId);
        });
        modelBuilder.Entity<EventRow>(raised =>
        {
            raised.ToTable("events").HasKey(row => row.EventId);
            raised.Property(row => row.EventId).HasColumnName("eventid");
            raised.Property(row => row.Source).HasColumnName("source");
            raised.Property(row => row.ObjectKind).HasColumnName("object");
            raised.Property(row => row.ObjectId).HasColumnName("objectid");
            raised.Property(row => row.Clock).HasColumnName("clock");
            raised.Property(row => row.Value).HasColumnName("value");
        });
        string[] tables =
        [
            "history", "history_uint", "history_str", "history_text", "history_log"
        ];
        foreach (string table in tables)
        {
            modelBuilder.SharedTypeEntity<HistoryRow>(
                table,
                history => MapHistory(history.ToTable(table)));
        }
    }

    private static void MapHistory(EntityTypeBuilder<HistoryRow> history)
    {
        history.HasKey(row => new { row.ItemId, row.Clock, row.Nanoseconds });
        history.Property(row => row.ItemId).HasColumnName("itemid");
        history.Property(row => row.Clock).HasColumnName("clock");
        history.Property(row => row.Nanoseconds).HasColumnName("ns");
    }
}
