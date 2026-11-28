// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Represents an active proxy being set up, in the shape of <c>IHttpClientBuilder</c>: its name and the container it's
/// registered in, from <see cref="IZabbixProxyBuilder"/>. <see cref="ZabbixActiveProxyBuilderExtensions"/> holds its own
/// verbs, and <see cref="ZabbixProxyBuilderExtensions"/> the ones a passive proxy has too.
/// <see cref="ZabbixActiveProxy.CreateBuilder"/> returns one over a container of its own, and
/// <see cref="ZabbixActiveProxyServiceCollectionExtensions.AddZabbixActiveProxy"/> one over the application's.
/// </summary>
public interface IZabbixActiveProxyBuilder : IZabbixProxyBuilder
{
    // An active proxy connects to its server, as Zabbix's TLSConnect says, with its options' Connection.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting)
        => Services.Configure<ZabbixProxyOptions>(Name, options => setting.Apply(options.Connection));
}
