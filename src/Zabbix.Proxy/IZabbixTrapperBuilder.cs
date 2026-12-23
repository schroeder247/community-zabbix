// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Community.Zabbix.Listening;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Represents a push agent's trapper being set up, the nested builder <c>WithTrapper(configure)</c> hands its delegate, as
/// <c>UseSqlServer</c> hands its own to configure one part of a context. <see cref="ZabbixPeersBuilderExtensions"/> holds the
/// verbs that say where the trapper listens and who may send to it, and <see cref="ZabbixConnectionBuilderExtensions"/> the
/// ones that protect and time a connection: a key or a certificate a sender would connect with is what the trapper presents.
/// </summary>
/// <remarks>
/// It has the agent's name and container, and the verbs write the agent's <see cref="ZabbixListenerOptions"/> of that name,
/// which the trapper reads at start. Only the push agent's <c>WithTrapper</c> makes one.
/// </remarks>
/// <example>
/// <code language="csharp">
/// agent.WithTrapper(t => t.ListenAnyIP(10051)
///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
///     .AllowPsk("relay", key));
/// </code>
/// </example>
public interface IZabbixTrapperBuilder : IZabbixPeersBuilder, IZabbixConnectionBuilder
{
    /// <summary>The agent's name: the name of the trapper's options, and the key the trapper is registered under.</summary>
    new string Name { get; }

    /// <summary>The container the agent and its trapper are registered in.</summary>
    new IServiceCollection Services { get; }

    // The trapper's options are a listener's, named after the agent.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixPeersBuilder.ConfigureListener(Action<ZabbixListenerOptions> configure)
        => Services.Configure(Name, configure);

    // A trapper takes the connections senders make, as a listener does: the connection verbs set what it presents.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting)
        => Services.Configure<ZabbixListenerOptions>(Name, options => ZabbixListenerTls.Connect(options, setting));
}
