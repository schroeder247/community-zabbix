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
/// Represents a wire client being set up, in the shape of <c>IHttpClientBuilder</c>: its name and the container it's
/// registered in. <see cref="ZabbixWireClientBuilderExtensions"/> holds its own verbs, which write the client's named options
/// to <see cref="Services"/>, <see cref="ZabbixConnectionBuilderExtensions"/> the connection verbs it shares with the agents
/// and the proxies, and <see cref="ZabbixResilienceBuilderExtensions"/> the resilience verbs it shares with the agents and
/// the active proxy. <see cref="ZabbixWireClient.CreateBuilder"/> returns one over a container of its own, and
/// <see cref="ZabbixWireClientServiceCollectionExtensions.AddZabbixWireClient(IServiceCollection, string)"/> one over the
/// application's.
/// </summary>
public interface IZabbixWireClientBuilder : IZabbixConnectionBuilder, IZabbixResilienceBuilder
{
    /// <summary>The client's name: the name of its options, and the key it's registered under.</summary>
    new string Name { get; }

    /// <summary>The container the client is registered in.</summary>
    new IServiceCollection Services { get; }

    // A wire client keeps its connection in its named options, for the server and for every agent it reads from.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting)
        => Services.Configure<ZabbixWireClientOptions>(Name, options => setting.Apply(options.Connection));

    // A wire client keeps its pipelines' settings in its named options, its Request for every call.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixResilienceBuilder.ConfigureResilienceOptions(Action<ZabbixResilienceOptions> configure)
        => Services.Configure<ZabbixWireClientOptions>(Name, options => configure(options.Resilience));
}
