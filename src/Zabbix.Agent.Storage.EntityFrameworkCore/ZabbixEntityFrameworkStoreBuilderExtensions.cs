// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using Community.Zabbix.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

// The builder's verbs live where the builders do, so UseEntityFrameworkStore is found beside UseStore without a second
// using; the store itself stays in its own namespace, Storage/EntityFrameworkCore/.
namespace Community.Zabbix;

/// <summary>
/// Provides <c>UseEntityFrameworkStore</c>, which gives a push agent or a proxy a durable store on EF Core, the same on every
/// builder of one: <see cref="ZabbixPushAgent.CreateBuilder"/>'s and <c>AddZabbixPushAgent</c>'s, and a proxy's
/// <c>CreateBuilder</c>'s, <c>AddZabbixActiveProxy</c>'s and <c>AddZabbixPassiveProxy</c>'s.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixEntityFrameworkStoreBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixStoreBuilder
    {
        /// <summary>
        /// Uses a durable store on the database <paramref name="configureDatabase"/> describes, with the component's policy: one
        /// <see cref="ZabbixEntityFrameworkStore{T}"/> for each destination of a push agent, and one for a proxy's history, each
        /// in a table named after it. A value stays in the table until the server has it, so a restart loses nothing. A later
        /// <c>Use…Store</c> replaces it. The store sheds the oldest or refuses the incoming, and can't drop the newest: a push
        /// agent whose <c>FullMode</c> is <see cref="BoundedChannelFullMode.DropNewest"/> is refused when it's built, or when its
        /// host validates its options at start.
        /// </summary>
        /// <param name="configureDatabase">EF Core's options builder: <c>db =&gt; db.UseSqlite("Data Source=agent.db")</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configureDatabase"/> is <see langword="null"/>.</exception>
        public TBuilder UseEntityFrameworkStore(Action<DbContextOptionsBuilder> configureDatabase)
        {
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
        ///     .UseEntityFrameworkStore((provider, db) =&gt; db.UseSqlite(provider.GetRequiredService&lt;IConfiguration&gt;().GetConnectionString("buffer")));
        /// </code>
        /// </example>
        public TBuilder UseEntityFrameworkStore(Action<IServiceProvider, DbContextOptionsBuilder> configureDatabase)
        {
            ArgumentNullException.ThrowIfNull(configureDatabase);
            if (builder is IZabbixPushAgentBuilder agent)
                agent.Services.AddSingleton<IValidateOptions<ZabbixPushAgentOptions>>(new DropNewestRefused(agent.Name));
            return builder.UseStore((provider, policy, loggers, time, meters) =>
                new ZabbixEntityFrameworkStore<ZabbixValue>(database => configureDatabase(provider, database), policy, loggers, time, meters));
        }
    }

    // The store refuses DropNewest when it's built, at the agent's start, once for each destination: the agent's options are
    // refused for it first, where every other option is, so nothing has started when the agent says what to set.
    private sealed class DropNewestRefused(string agent) : IValidateOptions<ZabbixPushAgentOptions>
    {
        public ValidateOptionsResult Validate(string? name, ZabbixPushAgentOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            return name == agent && options.FullMode == BoundedChannelFullMode.DropNewest
                ? ValidateOptionsResult.Fail("FullMode cannot be DropNewest on the Entity Framework store: a durable store sheds the oldest (DropOldest) or refuses the incoming (DropWrite).")
                : ValidateOptionsResult.Skip;
        }
    }
}
