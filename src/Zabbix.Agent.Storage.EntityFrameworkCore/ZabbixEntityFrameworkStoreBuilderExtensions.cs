// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using Community.Zabbix.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

// The builder's verbs live where the builders do, so UseEntityFrameworkStore is found beside UseStore without a second
// using; the store itself stays in its own namespace, Storage/EntityFrameworkCore/.
namespace Community.Zabbix;

/// <summary>
/// Provides <c>UseEntityFrameworkStore</c>, which gives a push agent or a proxy a durable store on EF Core, and the
/// <c>UseHybridStore</c> that puts memory in front of one, the same on every
/// builder of one: <see cref="ZabbixPushAgent.CreateBuilder"/>'s and <c>AddZabbixPushAgent</c>'s, and a proxy's
/// <c>CreateBuilder</c>'s, <c>AddZabbixActiveProxy</c>'s and <c>AddZabbixPassiveProxy</c>'s.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixEntityFrameworkStoreBuilderExtensions
{
    internal const string Trimming = "The EF Core store builds its model by reflection. Publish without trimming or use the file store.";
    internal const string DynamicCode = "The EF Core store builds its model at runtime. Use the file store for Native AOT.";

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixStoreBuilder
    {
        /// <summary>
        /// Uses a durable store on the database <paramref name="configureDatabase"/> describes, with the component's policy: one
        /// <see cref="ZabbixEntityFrameworkStore{T}"/> for each destination of a push agent, and one for a proxy's history, each
        /// in a table named after it. A value stays in the table until the server has it, so a restart loses nothing. A later
        /// <c>Use…Store</c> replaces it. The store sheds the oldest or refuses the incoming, and can't drop the newest: while
        /// it's the store chosen, a push agent or a proxy whose <c>FullMode</c> is <see cref="BoundedChannelFullMode.DropNewest"/>
        /// is refused when it's built, or when its host validates its options at start.
        /// </summary>
        /// <param name="configureDatabase">EF Core's options builder: <c>db =&gt; db.UseSqlite("Data Source=agent.db")</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configureDatabase"/> is <see langword="null"/>.</exception>
        [RequiresUnreferencedCode(Trimming)]
        [RequiresDynamicCode(DynamicCode)]
        public TBuilder UseEntityFrameworkStore(Action<DbContextOptionsBuilder> configureDatabase)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configureDatabase);
            return builder.UseEntityFrameworkStore((_, database) => configureDatabase(database));
        }

        /// <summary>
        /// Uses a durable store on the database <paramref name="configureDatabase"/> describes from the component's container,
        /// as <c>UseEntityFrameworkStore(Action&lt;DbContextOptionsBuilder&gt;)</c> does: for a connection string, a data source or
        /// an interceptor the container holds. EF Core's <c>AddDbContext</c> takes the provider first in the same way.
        /// </summary>
        /// <param name="configureDatabase">EF Core's options builder, with the container: <c>(provider, db) =&gt; db.UseNpgsql(provider.GetRequiredService&lt;NpgsqlDataSource&gt;())</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configureDatabase"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.AddZabbixActiveProxy("proxy-01")
        ///     .UseEntityFrameworkStore((provider, db) =&gt; db.UseSqlite(
        ///         provider.GetRequiredService&lt;IConfiguration&gt;().GetConnectionString("buffer")));
        /// </code>
        /// </example>
        [RequiresUnreferencedCode(Trimming)]
        [RequiresDynamicCode(DynamicCode)]
        public TBuilder UseEntityFrameworkStore(Action<IServiceProvider, DbContextOptionsBuilder> configureDatabase)
        {
            ArgumentNullException.ThrowIfNull(configureDatabase);
            // Chosen as a durable store: the component's options refuse DropNewest only while it is the store chosen, so a later
            // Use…Store that replaces it takes the refusal away with it.
            builder.SetStore(context =>
                new ZabbixEntityFrameworkStore<ZabbixValue>(database => configureDatabase(context.Services, database), context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory), ZabbixStoreKind.Durable);
            return builder;
        }

        /// <summary>
        /// Keeps values in memory, and moves them to the database <paramref name="configureDatabase"/> describes when the server
        /// is away for long enough to fill it, and at stop: Zabbix proxy's <c>ProxyBufferMode=hybrid</c>. See
        /// <see cref="ZabbixHybridStore{T}"/>. For a store that needs no database, give <c>UseHybridStore</c> a directory. A
        /// later <c>Use…Store</c> replaces it.
        /// </summary>
        /// <param name="configureDatabase">EF Core's options builder: <c>db =&gt; db.UseNpgsql(connectionString)</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configureDatabase"/> is <see langword="null"/>.</exception>
        [RequiresUnreferencedCode(Trimming)]
        [RequiresDynamicCode(DynamicCode)]
        public TBuilder UseHybridStore(Action<DbContextOptionsBuilder> configureDatabase)
        {
            ArgumentNullException.ThrowIfNull(configureDatabase);
            return builder.UseHybridStore((_, database) => configureDatabase(database));
        }

        /// <summary>
        /// Keeps values in memory, and moves them to the database <paramref name="configureDatabase"/> describes from the
        /// component's container, as <c>UseHybridStore(Action&lt;DbContextOptionsBuilder&gt;)</c> does.
        /// </summary>
        /// <param name="configureDatabase">EF Core's options builder, with the container: <c>(provider, db) =&gt; db.UseNpgsql(provider.GetRequiredService&lt;NpgsqlDataSource&gt;())</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configureDatabase"/> is <see langword="null"/>.</exception>
        [RequiresUnreferencedCode(Trimming)]
        [RequiresDynamicCode(DynamicCode)]
        public TBuilder UseHybridStore(Action<IServiceProvider, DbContextOptionsBuilder> configureDatabase)
        {
            ArgumentNullException.ThrowIfNull(configureDatabase);
            return builder.UseHybridStore(context =>
                new ZabbixEntityFrameworkStore<ZabbixValue>(database => configureDatabase(context.Services, database), context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory));
        }
    }
}
