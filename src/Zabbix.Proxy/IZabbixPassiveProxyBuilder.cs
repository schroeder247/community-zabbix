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
/// Represents a passive proxy being set up, in the shape of <c>IHttpClientBuilder</c>: its name and the container it's
/// registered in, from <see cref="IZabbixProxyBuilder"/>. <see cref="ZabbixPassiveProxyBuilderExtensions"/> holds its own
/// verbs, and <see cref="ZabbixProxyBuilderExtensions"/> the ones an active proxy has too.
/// <see cref="ZabbixPassiveProxy.CreateBuilder"/> returns one over a container of its own, and
/// <see cref="ZabbixPassiveProxyServiceCollectionExtensions.AddZabbixPassiveProxy"/> one over the application's.
/// </summary>
public interface IZabbixPassiveProxyBuilder : IZabbixProxyBuilder
{
    // A passive proxy's server connects to its trapper, as Zabbix's TLSAccept says, so the connection verbs set the trapper.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting)
        => Services.Configure<ZabbixProxyOptions>(Name, options => ZabbixListenerTls.Connect(options.Trapper, setting));
}
