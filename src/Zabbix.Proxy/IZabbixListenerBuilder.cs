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
/// Represents a <see cref="ZabbixListener"/> being set up, in the shape of <c>IHttpClientBuilder</c>: its name and the
/// container it's registered in. <see cref="ZabbixListenerBuilderExtensions"/> holds its own verbs (where it binds and what
/// answers a request), <see cref="ZabbixPeersBuilderExtensions"/> the verbs that say who may connect, and
/// <see cref="ZabbixConnectionBuilderExtensions"/> the ones that protect and time a connection: a key or a certificate a
/// client would connect with is what the listener presents.
/// <see cref="ZabbixListener.CreateBuilder"/> returns one over a container of its own, and
/// <see cref="ZabbixListenerServiceCollectionExtensions.AddZabbixListener"/> one over the application's.
/// </summary>
public interface IZabbixListenerBuilder : IZabbixPeersBuilder, IZabbixConnectionBuilder
{
    /// <summary>The listener's name: the name of its options, and the key it's registered under.</summary>
    new string Name { get; }

    /// <summary>The container the listener is registered in.</summary>
    new IServiceCollection Services { get; }

    // A listener's options are its own, named after it.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixPeersBuilder.ConfigureListener(Action<ZabbixListenerOptions> configure)
        => Services.Configure(Name, configure);

    // A listener takes the connections a client makes, as a passive proxy's trapper takes its server's.
    [SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
        Justification = "The member is internal: the shared verbs call it to reach this builder's options, and a type that implements the interface has no use for it.")]
    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting)
        => Services.Configure<ZabbixListenerOptions>(Name, options => ZabbixListenerTls.Connect(options, setting));
}
