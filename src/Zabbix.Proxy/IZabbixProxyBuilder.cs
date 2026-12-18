// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Represents a proxy being set up, in the shape of <c>IHttpClientBuilder</c>: its name and the container it's registered
/// in. <see cref="ZabbixProxyBuilderExtensions"/> holds the verbs both proxies have, the store's verbs
/// (<see cref="ZabbixStoreBuilderExtensions"/>) and the peers verbs (<see cref="ZabbixPeersBuilderExtensions"/>) are the
/// ones a push agent and a passive agent have, and the connection verbs (<see cref="ZabbixConnectionBuilderExtensions"/>)
/// the ones the wire client and the agents have. <see cref="IZabbixActiveProxyBuilder"/> and
/// <see cref="IZabbixPassiveProxyBuilder"/> are each proxy's own, and each says where its connection is kept.
/// </summary>
public interface IZabbixProxyBuilder : IZabbixStoreBuilder, IZabbixPeersBuilder, IZabbixConnectionBuilder
{
    /// <summary>The proxy's name as the server knows it: the name of its options, and the key it's registered under.</summary>
    new string Name { get; }

    /// <summary>The container the proxy is registered in.</summary>
    new IServiceCollection Services { get; }

    // A proxy keeps its history store in its named options, built at start.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixStoreBuilder.SetStore(ZabbixStoreFactory? create, bool refusesDropNewest)
        => Services.Configure<ZabbixProxyOptions>(Name, options =>
        {
            options.Storage = create;
            options.StorageRefusesDropNewest = refusesDropNewest;
        });

    // A proxy's listener is its trapper.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixPeersBuilder.ConfigureListener(Action<ZabbixListenerOptions> configure)
        => Services.Configure<ZabbixProxyOptions>(Name, options => configure(options.Trapper));
}
