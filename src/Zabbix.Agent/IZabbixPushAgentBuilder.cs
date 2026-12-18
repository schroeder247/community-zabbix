// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Represents a push agent being set up, in the shape of <c>IHttpClientBuilder</c>: its name and the container it's
/// registered in. The name is the agent's options' name, the key it's registered under, and its host name unless set.
/// <see cref="ZabbixPushAgentBuilderExtensions"/> holds its verbs, which write the agent's named options to
/// <see cref="Services"/>, <see cref="ZabbixStoreBuilderExtensions"/> the store verbs it shares with the proxies,
/// <see cref="ZabbixConnectionBuilderExtensions"/> the connection verbs it shares with the wire client, the active agent and
/// the proxies, <see cref="ZabbixResilienceBuilderExtensions"/> the resilience verbs it shares with the wire client, the
/// active agent and the active proxy, and <see cref="ZabbixMeterBuilderExtensions"/> the meter verbs it shares with the active
/// agent. <see cref="ZabbixPushAgent.CreateBuilder"/> returns one over a container of its own, and
/// <see cref="ZabbixPushAgentServiceCollectionExtensions.AddZabbixPushAgent"/> one over the application's.
/// </summary>
public interface IZabbixPushAgentBuilder : IZabbixStoreBuilder, IZabbixConnectionBuilder, IZabbixResilienceBuilder, IZabbixMeterBuilder
{
    /// <summary>The agent's name: the name of its options, the key it's registered under, and its host name unless set.</summary>
    new string Name { get; }

    /// <summary>The container the agent is registered in.</summary>
    new IServiceCollection Services { get; }

    // A push agent keeps its store in its named options, built at start once for each destination.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixStoreBuilder.SetStore(ZabbixStoreFactory? create, bool refusesDropNewest)
        => Services.Configure<ZabbixPushAgentOptions>(Name, options =>
        {
            options.Storage = create;
            options.StorageRefusesDropNewest = refusesDropNewest;
        });

    // A push agent keeps its connection in its named options, one for every destination.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting)
        => Services.Configure<ZabbixPushAgentOptions>(Name, options => setting.Apply(options.Connection));

    // A push agent keeps its pipelines' settings in its named options: its Upload, one instance for every destination.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixResilienceBuilder.ConfigureResilienceOptions(Action<ZabbixResilienceOptions> configure)
        => Services.Configure<ZabbixPushAgentOptions>(Name, options => configure(options.Resilience));

    // A push agent keeps its meter settings in its named options: how often its meters are read and sent.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixMeterBuilder.ConfigureMeterOptions(Action<ZabbixMeterOptions> configure)
        => Services.Configure<ZabbixPushAgentOptions>(Name, options => configure(options.Meters));
}
