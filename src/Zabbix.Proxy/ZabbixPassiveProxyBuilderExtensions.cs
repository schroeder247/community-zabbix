// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Community.Zabbix.Hosting;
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
        /// the proxy's <c>failed</c> answer; <see cref="ZabbixProxyConfigurationVerdict.Accepted"/> takes it. A handler that
        /// throws is logged (event 7034) and keeps the one held, and the server reads <c>failed</c>. Without it, every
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
        /// Shows each configuration the server pushes to <paramref name="handler"/>, which takes a service from the proxy's
        /// container, resolved for each push in a scope of its own that ends when the handler returns; otherwise as
        /// <c>OnConfiguration(handler)</c>. A later <c>OnConfiguration</c> replaces it.
        /// </summary>
        /// <typeparam name="TService">The service the handler takes.</typeparam>
        /// <param name="handler">Takes the service, the configuration pushed and the one held, and answers whether to take it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnConfiguration<TService>(Func<TService, ZabbixProxyConfiguration, ZabbixProxyConfiguration, CancellationToken, ValueTask<ZabbixProxyConfigurationVerdict>> handler)
            where TService : notnull
        {
            ArgumentNullException.ThrowIfNull(handler);
            return builder.WithServices<TBuilder, TService>("OnConfiguration", (options, services) => options.ConfigurationHandler = (incoming, held, cancellationToken)
                => ZabbixServiceDelegates.ReadAsync<TService, ZabbixProxyConfigurationVerdict>(services, (service, token) => handler(service, incoming, held, token), cancellationToken));
        }
    }
}
