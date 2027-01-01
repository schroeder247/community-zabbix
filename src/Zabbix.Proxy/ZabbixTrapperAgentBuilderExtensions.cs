// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using Community.Zabbix.Listening;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Provides a push agent's trapper verb, the same on the builder <see cref="ZabbixPushAgent.CreateBuilder"/> returns and on
/// the one <c>AddZabbixPushAgent</c> returns. It lives in this package because the listener is this package's: the trapper
/// has a builder of its own, <see cref="IZabbixTrapperBuilder"/>, which takes the verbs a listener takes.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixTrapperAgentBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPushAgentBuilder
    {
        /// <summary>
        /// Sets the agent's trapper on every interface at <paramref name="port"/>, as <c>WithTrapper(t =&gt; t.ListenAnyIP(port))</c>
        /// does. Name its peers in a later <c>WithTrapper(configure)</c> or in configuration.
        /// </summary>
        /// <param name="port">The port; <c>0</c> lets the platform pick one.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> isn't 0 to 65535.</exception>
        public TBuilder WithTrapper(int port) => builder.WithTrapper(trapper => trapper.ListenAnyIP(port));

        /// <summary>
        /// Sets the agent's trapper, a source: values that <c>zabbix_sender</c> or another agent sends flow into the agent's
        /// stores and on to its servers, a sender relay. <paramref name="configure"/> says where it listens
        /// (<c>Listen…</c>), who may send (<c>AllowPeer</c>, <c>AllowPsk</c>) and how a connection is protected and timed
        /// (<c>WithPsk</c>, <c>WithCertificate</c>, <c>WithTimeout</c>); without a <c>Listen…</c> call it listens on port
        /// 10051 of every IPv4 interface. You must name its peers. The trapper starts after the agent and stops before it,
        /// and its intake holds as many values as each of the agent's stores, <see cref="ZabbixPushAgentOptions.MaxItems"/>.
        /// An agent has one trapper: a later <c>WithTrapper</c> applies after this one, so its <c>Listen…</c> calls add
        /// endpoints. The options are read once, at start, so a reload doesn't move the port.
        /// </summary>
        /// <param name="configure">Sets the trapper up, on a builder with the agent's name and container.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// agent.WithTrapper(t => t.ListenAnyIP(10051)
        ///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
        ///     .AllowPsk("relay", key));
        /// </code>
        /// </example>
        public TBuilder WithTrapper(Action<IZabbixTrapperBuilder> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            OptionsBuilder<ZabbixListenerOptions> options = builder.Services.AddOptions<ZabbixListenerOptions>(builder.Name);
            configure(new ZabbixTrapperBuilder(builder.Name, builder.Services));
            return builder.RegisterTrapper(options);
        }

        /// <summary>
        /// Sets the agent's trapper from a configuration section, a push agent's document row's <c>Trapper</c> subsection, as
        /// <c>WithTrapper(configure)</c> sets it in code: Zabbix's <c>Address</c> list and one <c>Port</c>, the trapper port,
        /// 10051, when the section names none.
        /// </summary>
        /// <param name="section">The trapper's section.</param>
        /// <returns>The builder.</returns>
        public TBuilder WithTrapper(IConfiguration section)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(section);
            OptionsBuilder<ZabbixListenerOptions> options = builder.Services.AddOptions<ZabbixListenerOptions>(builder.Name)
                .Configure(o => o.Port = ZabbixServerNode.DefaultPort)
                .Bind(section);
            return builder.RegisterTrapper(options);
        }

        private TBuilder RegisterTrapper(OptionsBuilder<ZabbixListenerOptions> options)
        {
            options.ValidateOnStart();
            builder.Services.AddZabbixSocketTransport();
            builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ZabbixListenerOptions>, ZabbixListenerOptionsValidator>());
            var key = new ZabbixTrapperKey(builder.Name);
            int before = builder.Services.Count;
            builder.Services.TryAddKeyedSingleton(key, static (provider, k) =>
            {
                string name = ((ZabbixTrapperKey)k!).Name;
                int maxItems = provider.GetRequiredService<IOptionsMonitor<ZabbixPushAgentOptions>>().Get(name).MaxItems ?? ZabbixStorePolicy<ZabbixValue>.DefaultMaxItems;
                return new ZabbixTrapperSource(provider.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>().Get(name), maxItems,
                    provider.GetRequiredKeyedService<IConnectionListenerFactory>(ZabbixListener.TransportKey), provider.GetRequiredService<ILoggerFactory>(),
                    provider.GetRequiredService<TimeProvider>(), provider.GetService<IMeterFactory>());
            });
            if (builder.Services.Count == before) return builder;                            // this agent's trapper is registered: configured above, sourced once

            // Hosted services start in registration order and stop in reverse, and the agent was registered first: the
            // trapper therefore starts after the agent and stops before it, which is what a source wants: the agent is
            // pumping when the port opens, and the port closes (the source ends) before the agent drains. A builder's own
            // container has no host: the agent it builds starts and stops what the container hosts in the same order. The
            // intake is a source that ends by completion: the agent's stop doesn't cut it, so what the senders were told was
            // processed reaches the store.
            builder.Services.AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<ZabbixTrapperSource>(key));
            return builder.AddSource(provider => provider.GetRequiredKeyedService<ZabbixTrapperSource>(key).TakeEdge());
        }
    }
}
