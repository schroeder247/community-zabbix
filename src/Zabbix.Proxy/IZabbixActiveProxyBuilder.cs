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
/// Represents an active proxy being set up, in the shape of <c>IHttpClientBuilder</c>: its name and the container it's
/// registered in. <see cref="ZabbixActiveProxyBuilderExtensions"/> holds its own verbs,
/// <see cref="ZabbixProxyBuilderExtensions"/> the ones a passive proxy has too, and
/// <see cref="ZabbixResilienceBuilderExtensions"/> the resilience verbs it shares with the wire client and the agents.
/// <see cref="ZabbixActiveProxy.CreateBuilder"/> returns one over a container of its own, and
/// <see cref="ZabbixActiveProxyServiceCollectionExtensions.AddZabbixActiveProxy"/> one over the application's.
/// </summary>
public interface IZabbixActiveProxyBuilder : IZabbixProxyBuilder, IZabbixResilienceBuilder
{
    /// <summary>The proxy's name as the server knows it: the name of its options, and the key it's registered under.</summary>
    new string Name { get; }

    /// <summary>The container the proxy is registered in.</summary>
    new IServiceCollection Services { get; }

    // An active proxy connects to its server, as Zabbix's TLSConnect says, with its options' Connection.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting)
        => Services.Configure<ZabbixProxyOptions>(Name, options => setting.Apply(options.Connection));

    // An active proxy keeps its pipelines' settings in its named options: its Config and its Upload.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixResilienceBuilder.ConfigureResilienceOptions(Action<ZabbixResilienceOptions> configure)
        => Services.Configure<ZabbixProxyOptions>(Name, options => configure(options.Resilience));
}
