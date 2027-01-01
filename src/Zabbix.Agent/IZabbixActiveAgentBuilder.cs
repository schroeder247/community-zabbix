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
/// Represents an active agent being set up, in the shape of <c>IHttpClientBuilder</c>: its name and the container it's
/// registered in, which its item builder and its connection builder share. <see cref="ZabbixActiveAgentBuilderExtensions"/>
/// holds its own verbs, the item verbs (<c>AddItem</c>, <c>AddItems</c>, <c>AddPlugins</c>) are the ones a passive agent
/// has, the connection verbs (<see cref="ZabbixConnectionBuilderExtensions"/>) the ones the wire client, the push agent
/// and the proxies have, and the resilience verbs (<see cref="ZabbixResilienceBuilderExtensions"/>) the ones the wire client,
/// the push agent and the active proxy have, and the meter verbs (<see cref="ZabbixMeterBuilderExtensions"/>) the ones the push agent has.
/// <see cref="ZabbixActiveAgent.CreateBuilder"/> returns one over a container of its own, and
/// <see cref="ZabbixActiveAgentServiceCollectionExtensions.AddZabbixActiveAgent"/> one over the application's.
/// </summary>
public interface IZabbixActiveAgentBuilder : IZabbixItemsBuilder, IZabbixConnectionBuilder, IZabbixResilienceBuilder, IZabbixMeterBuilder
{
    /// <summary>The agent's name: the name of its options, the key it's registered under, and its host name unless set.</summary>
    new string Name { get; }

    /// <summary>The container the agent is registered in.</summary>
    new IServiceCollection Services { get; }

    // An active agent keeps its connection in its named options, one for every destination.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting)
        => Services.Configure<ZabbixActiveAgentOptions>(Name, options => setting.Apply(options.Connection));

    // An active agent keeps its pipelines' settings in its named options: its Config and Upload, for every destination.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixResilienceBuilder.ConfigureResilienceOptions(Action<ZabbixResilienceOptions> configure)
        => Services.Configure<ZabbixActiveAgentOptions>(Name, options => configure(options.Resilience));

    // An active agent keeps its meter settings in its named options: how often an interval closes, what a histogram gives.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixMeterBuilder.ConfigureMeterOptions(Action<ZabbixMeterOptions> configure)
        => Services.Configure<ZabbixActiveAgentOptions>(Name, options => configure(options.Meters));
}
