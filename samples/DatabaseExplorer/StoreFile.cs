// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace DatabaseExplorer;

/// <summary>A value that waits in a store for its server.</summary>
public sealed class StoredValue
{
    /// <summary>The order the store took it in, and the order it's sent in.</summary>
    public long Sequence { get; init; }

    public required string HostName { get; init; }

    public required string Key { get; init; }

    public required string Value { get; init; }

    public DateTimeOffset Clock { get; init; }
}

/// <summary>
/// The SQLite file an agent or a proxy keeps its unsent values in (<c>UseEntityFrameworkStore</c>),
/// to read beside the process that owns it. Reading through a store of the SDK's own would lease
/// the values, and a store has one consumer.
/// </summary>
public sealed class StoreFile(DbContextOptions<StoreFile> options) : DbContext(options)
{
    /// <summary>
    /// Opens nothing yet: the first query opens the file, and fails if there is none.
    /// </summary>
    /// <param name="path">The file.</param>
    public StoreFile(string path)
        : this(new DbContextOptionsBuilder<StoreFile>()
            .UseSqlite(
                new SqliteConnectionStringBuilder
                {
                    DataSource = path,
                    Mode = SqliteOpenMode.ReadOnly
                }.ConnectionString)
            .Options)
    {
    }

    /// <summary>The tables of the stores in the file, one for each destination.</summary>
    public IQueryable<string> Tables()
        => Database.SqlQuery<string>(
            $"SELECT name AS Value FROM sqlite_schema WHERE type = 'table' AND name LIKE 'zbx!_store!_%' ESCAPE '!'");

    /// <summary>
    /// The values that wait in one of <see cref="Tables"/>, the next to be sent first.
    /// </summary>
    /// <param name="table">The table.</param>
    [SuppressMessage(
        "Security",
        "EF1003:Possible SQL injection",
        Justification = "A table's name can't be a parameter: the provider's helper quotes it.")]
    public IQueryable<StoredValue> Waiting(string table)
        => Set<StoredValue>()
            .FromSqlRaw(
                "SELECT * FROM " + this.GetService<ISqlGenerationHelper>().DelimitIdentifier(table))
            .OrderBy(value => value.Sequence);

    // The columns are the properties of the SDK's ZabbixValue, and the store's own start with two
    // underscores.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<StoredValue>(value =>
        {
            value.HasNoKey();
            value.Property(row => row.Sequence).HasColumnName("__seq");
            value
                .Property(row => row.Clock)
                .HasConversion(
                    time => (time - DateTimeOffset.UnixEpoch).Ticks * 100,
                    nanoseconds => DateTimeOffset.UnixEpoch.AddTicks(nanoseconds / 100));
        });
}
