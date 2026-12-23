// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs that choose where a push agent or a proxy keeps values until its server has them, the same on every
/// builder of one: the builders <c>CreateBuilder</c> returns and the ones <c>AddZabbixPushAgent</c>,
/// <c>AddZabbixActiveProxy</c> and <c>AddZabbixPassiveProxy</c> return. A later <c>Use…Store</c> replaces an earlier one.
/// </summary>
/// <remarks>
/// A push agent builds a store for each destination, and a proxy one for its history. The store's policy is the
/// component's: its <c>MaxItems</c>, <c>FullMode</c>, <c>MemoryBufferSize</c> and <c>MemoryBufferAge</c>, and a proxy's offline buffer and admission rule.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixStoreBuilderExtensions
{
    /// <summary>Why a component's options are refused when its chosen store is durable and its <c>FullMode</c> is <c>DropNewest</c>.</summary>
    internal const string DropNewestRefused = "FullMode cannot be DropNewest on a durable store, such as the file store or the Entity Framework store: it sheds the oldest (DropOldest) or refuses the incoming (DropWrite).";

    /// <summary>Why a component's options are refused when they limit the in-memory store's bytes and its <c>FullMode</c> is <c>DropNewest</c>.</summary>
    internal const string DropNewestBytesRefused = "FullMode cannot be DropNewest with a MemoryBufferSize: use DropOldest or DropWrite.";

    /// <summary>What keeps a component's options from the store chosen, if anything does.</summary>
    /// <param name="kind">What the store is.</param>
    /// <param name="mode">The options' full mode.</param>
    /// <param name="memoryBufferSize">The options' byte limit.</param>
    /// <returns>The reason, or <see langword="null"/>.</returns>
    internal static string? GetModeRefusal(ZabbixStoreKind kind, BoundedChannelFullMode mode, long? memoryBufferSize)
        => mode != BoundedChannelFullMode.DropNewest ? null
        : kind is ZabbixStoreKind.Durable or ZabbixStoreKind.Hybrid ? DropNewestRefused
        : kind is ZabbixStoreKind.Memory && memoryBufferSize is not null ? DropNewestBytesRefused
        : null;

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixStoreBuilder
    {
        /// <summary>
        /// Uses a store other than the in-memory one, a durable one, which <paramref name="create"/> builds at start from the
        /// store's policy and the component's logging, clock and meters: once for each destination of a push agent, and once
        /// for a proxy's history. The policy carries the component's cap and full mode, and names the store after the
        /// component. Each call must return a store of its own. A later <c>Use…Store</c> replaces it.
        /// </summary>
        /// <param name="create">Builds one store from what its constructor takes: <c>(policy, loggers, time, meters) =&gt; new MyStore(policy, loggers, time, meters)</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="create"/> is <see langword="null"/>.</exception>
        public TBuilder UseStore(Func<ZabbixStorePolicy<ZabbixValue>, ILoggerFactory, TimeProvider, IMeterFactory?, ZabbixStore<ZabbixValue>> create)
        {
            ArgumentNullException.ThrowIfNull(create);
            return builder.UseStore((_, policy, loggers, time, meters) => create(policy, loggers, time, meters));
        }

        /// <summary>
        /// Uses a store other than the in-memory one, which <paramref name="create"/> builds at start from the component's
        /// container, the store's policy, and the component's logging, clock and meters: once for each destination of a push
        /// agent, and once for a proxy's history. Each call must return a store of its own. A later <c>Use…Store</c> replaces it.
        /// </summary>
        /// <param name="create">Builds one store: <c>(provider, policy, loggers, time, meters) =&gt; …</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="create"/> is <see langword="null"/>.</exception>
        public TBuilder UseStore(Func<IServiceProvider, ZabbixStorePolicy<ZabbixValue>, ILoggerFactory, TimeProvider, IMeterFactory?, ZabbixStore<ZabbixValue>> create)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(create);
            builder.SetStore((provider, policy, loggers, time, meters) => create(provider, policy, loggers, time, meters), ZabbixStoreKind.Custom);
            return builder;
        }

        /// <summary>
        /// Uses a durable store in plain files beneath <paramref name="directory"/>, with the component's policy: one
        /// <see cref="ZabbixFileStore"/> for each destination of a push agent, and one for a proxy's history, each in a
        /// directory named after it. Every value is on the disk before it's sent, so a crash loses none. It needs no database
        /// and no other package. A later <c>Use…Store</c> replaces it.
        /// </summary>
        /// <param name="directory">The directory that holds the stores' own; made when it isn't there. Two components may share it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="directory"/> is empty or white space.</exception>
        public TBuilder UseFileStore(string directory)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(directory);
            builder.SetStore((_, policy, loggers, time, meters) => new ZabbixFileStore(directory, policy, loggers, time, meters), ZabbixStoreKind.Durable);
            return builder;
        }

        /// <summary>
        /// Keeps values in memory, and moves them to files beneath <paramref name="directory"/> when the server is away for
        /// long enough to fill it, and at stop: Zabbix proxy's <c>ProxyBufferMode=hybrid</c>, and the choice for most proxies.
        /// See <see cref="ZabbixHybridStore{T}"/>. A later <c>Use…Store</c> replaces it.
        /// </summary>
        /// <param name="directory">The directory that holds the stores' own; made when it isn't there. Two components may share it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="directory"/> is empty or white space.</exception>
        public TBuilder UseHybridStore(string directory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directory);
            return builder.UseHybridStore((policy, loggers, time, meters) => new ZabbixFileStore(directory, policy, loggers, time, meters));
        }

        /// <summary>
        /// Keeps values in memory, and moves them to the durable store <paramref name="createDurable"/> builds when the server is
        /// away for long enough to fill it, and at stop. A later <c>Use…Store</c> replaces it.
        /// </summary>
        /// <param name="createDurable">Builds one durable store from what its constructor takes, as <c>UseStore</c>'s does. The hybrid store disposes it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="createDurable"/> is <see langword="null"/>.</exception>
        public TBuilder UseHybridStore(Func<ZabbixStorePolicy<ZabbixValue>, ILoggerFactory, TimeProvider, IMeterFactory?, ZabbixPersistentStore<ZabbixValue>> createDurable)
        {
            ArgumentNullException.ThrowIfNull(createDurable);
            return builder.UseHybridStore((_, policy, loggers, time, meters) => createDurable(policy, loggers, time, meters));
        }

        /// <summary>
        /// Keeps values in memory, and moves them to the durable store <paramref name="createDurable"/> builds from the
        /// component's container when the server is away for long enough to fill it, and at stop. A later <c>Use…Store</c>
        /// replaces it.
        /// </summary>
        /// <param name="createDurable">Builds one durable store: <c>(provider, policy, loggers, time, meters) =&gt; …</c>. The hybrid store disposes it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="createDurable"/> is <see langword="null"/>.</exception>
        public TBuilder UseHybridStore(Func<IServiceProvider, ZabbixStorePolicy<ZabbixValue>, ILoggerFactory, TimeProvider, IMeterFactory?, ZabbixPersistentStore<ZabbixValue>> createDurable)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(createDurable);
            builder.SetStore((provider, policy, loggers, time, meters) => new ZabbixHybridStore<ZabbixValue>(createDurable(provider, policy, loggers, time, meters), loggers, time, meters), ZabbixStoreKind.Hybrid);
            return builder;
        }

        /// <summary>
        /// Uses the in-memory store, which is the default: it replaces a store an earlier <c>Use…Store</c> chose. Its cap is
        /// the component's <c>MaxItems</c>.
        /// </summary>
        /// <returns>The builder.</returns>
        public TBuilder UseMemoryStore()
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.SetStore(null, ZabbixStoreKind.Memory);
            return builder;
        }
    }
}
