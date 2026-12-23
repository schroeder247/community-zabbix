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
/// Represents a passive agent being set up, in the shape of <c>IHttpClientBuilder</c>: its name and the container it's
/// registered in, which its item verbs, its peers verbs and its connection verbs share. <see cref="ZabbixPassiveAgentBuilderExtensions"/>
/// holds its own verbs, the item verbs (<c>AddItem</c>, <c>AddItems</c>, <c>AddPlugins</c>) are the ones an active agent has, the
/// verbs that say who may poll it (<c>AllowPeer</c>, <c>AllowPsk</c>) the ones a proxy has, and the connection verbs
/// (<c>WithPsk</c>, <c>WithCertificate</c>, <c>WithTimeout</c>) the ones every component has: a key or a certificate is what
/// the agent presents to the server that polls it, as Zabbix's <c>TLSAccept</c>, <c>TLSPSKIdentity</c> and <c>TLSPSKFile</c> are.
/// <see cref="ZabbixPassiveAgent.CreateBuilder"/> returns one over a container of its own, and
/// <see cref="ZabbixPassiveAgentServiceCollectionExtensions.AddZabbixPassiveAgent"/> one over the application's.
/// </summary>
public interface IZabbixPassiveAgentBuilder : IZabbixItemsBuilder, IZabbixPeersBuilder, IZabbixConnectionBuilder
{
    /// <summary>The agent's name: the name of its options, the key it's registered under, and its host name unless set.</summary>
    new string Name { get; }

    /// <summary>The container the agent is registered in.</summary>
    new IServiceCollection Services { get; }

    // A passive agent's options are its listener's.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixPeersBuilder.ConfigureListener(Action<ZabbixListenerOptions> configure)
        => Services.Configure<ZabbixPassiveAgentOptions>(Name, configure);

    // A passive agent's server connects to it, as a passive proxy's does, so the connection verbs set its listener.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting)
        => Services.Configure<ZabbixPassiveAgentOptions>(Name, options => ZabbixListenerTls.Connect(options, setting));
}
