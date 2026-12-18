// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Represents a builder of a component that keeps values in a store until its server has them: a push agent or a proxy.
/// <see cref="ZabbixStoreBuilderExtensions"/> holds the verbs that choose the store, <c>UseStore</c> and <c>UseMemoryStore</c>,
/// and <c>Community.Zabbix.Agent.Storage.EntityFrameworkCore</c> adds <c>UseEntityFrameworkStore</c>, so each verb is written
/// once for every such builder.
/// </summary>
/// <remarks>
/// It has the name and the container every builder has, as <c>IHttpClientBuilder</c> does. The component's own builder,
/// <see cref="IZabbixPushAgentBuilder"/> or <c>IZabbixProxyBuilder</c>, says where the store it chooses is kept. Only those
/// builders implement it.
/// </remarks>
public interface IZabbixStoreBuilder
{
    /// <summary>The component's name: the name of its options, and the key it's registered under.</summary>
    string Name { get; }

    /// <summary>The container the component is registered in.</summary>
    IServiceCollection Services { get; }

    /// <summary>Sets the store the component builds when it starts.</summary>
    /// <param name="create">Builds the store from the component's container, the store's policy, and the component's logging, clock and meters; <see langword="null"/> for the in-memory store.</param>
    /// <param name="refusesDropNewest">Whether the store is durable and so refuses <c>DropNewest</c>: the component's options are refused for it while it's the store chosen.</param>
    internal void SetStore(ZabbixStoreFactory? create, bool refusesDropNewest);
}
