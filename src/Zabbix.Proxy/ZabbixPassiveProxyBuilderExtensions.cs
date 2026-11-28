// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Community.Zabbix.Proxy;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs of a passive proxy's builder, the same on the builder <see cref="ZabbixPassiveProxy.CreateBuilder"/>
/// returns and on the one <see cref="ZabbixPassiveProxyServiceCollectionExtensions.AddZabbixPassiveProxy"/> returns. Each verb
/// writes the proxy's named options, which apply in the order of the calls, and returns the builder it was called on. The
/// verbs an active proxy has too are <see cref="ZabbixProxyBuilderExtensions"/>', and the connection verbs,
/// <see cref="ZabbixConnectionBuilderExtensions"/>', set the trapper the server connects to: <c>WithPsk</c> is the proxy's
/// own key, as Zabbix's <c>TLSAccept=psk</c>, <c>TLSPSKIdentity</c> and <c>TLSPSKFile</c> are.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixPassiveProxyBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPassiveProxyBuilder
    {
        /// <summary>
        /// Shows each configuration the server pushes to <paramref name="handler"/> before it replaces the one held, which it
        /// may refuse: <see cref="ZabbixProxyConfigurationVerdict.Refuse"/> keeps the one held, and the server reads the reason in
        /// the proxy's <c>failed</c> answer; <see cref="ZabbixProxyConfigurationVerdict.Accepted"/> takes it. Without it, every
        /// configuration is taken. A later <c>OnConfiguration</c> replaces it.
        /// </summary>
        /// <param name="handler">Takes the configuration pushed and the one held, and answers whether to take it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.OnConfiguration((incoming, held, cancellationToken) => ValueTask.FromResult(incoming.Hosts.Count > 10_000
        ///     ? ZabbixProxyConfigurationVerdict.Refuse("This proxy takes at most 10,000 hosts.")
        ///     : ZabbixProxyConfigurationVerdict.Accepted));
        /// </code>
        /// </example>
        public TBuilder OnConfiguration(Func<ZabbixProxyConfiguration, ZabbixProxyConfiguration, CancellationToken, ValueTask<ZabbixProxyConfigurationVerdict>> handler)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(handler);
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.ConfigurationHandler = handler);
            return builder;
        }

        /// <summary>
        /// Answers the <c>zabbix.stats</c> requests the proxy receives with what <paramref name="handler"/> returns, as the
        /// reply's <c>data</c>. Without it, or when it answers <see langword="null"/> or throws, the reply is <c>success</c> with
        /// an empty <c>data</c>, and a failure is logged. A later <c>OnStatistics</c> replaces it.
        /// </summary>
        /// <param name="handler">Takes the request, the internal statistics or the queue's, and answers the reply's <c>data</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnStatistics(Func<ZabbixProxyStatisticsRequest, CancellationToken, ValueTask<IReadOnlyDictionary<string, JsonElement>?>> handler)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(handler);
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.StatisticsHandler = handler);
            return builder;
        }
    }
}
