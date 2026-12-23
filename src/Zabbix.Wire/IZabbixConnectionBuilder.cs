// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Represents a builder of a component that speaks the Zabbix protocol with a server: the wire client, the push and active
/// agents, and the active and passive proxies. <see cref="ZabbixConnectionBuilderExtensions"/> holds the verbs that protect
/// and time that connection, <c>WithPsk</c>, <c>WithCertificate</c>, <c>WithTimeout</c> and <c>WithCompression</c>, so each
/// verb is written once for every such builder.
/// </summary>
/// <remarks>
/// It has the name and the container every builder has, as <c>IHttpClientBuilder</c> does. The component's own builder says
/// where its connection's settings are kept: a component that connects keeps them in its options' <c>Connection</c>, and a
/// passive proxy, whose server connects to it, in its trapper's options. Only those builders implement it.
/// </remarks>
public interface IZabbixConnectionBuilder
{
    /// <summary>The component's name: the name of its options, and the key it's registered under.</summary>
    string Name { get; }

    /// <summary>The container the component is registered in.</summary>
    IServiceCollection Services { get; }

    /// <summary>Applies what a connection verb sets to the component's connection, in order with the builder's other verbs.</summary>
    /// <param name="setting">What the verb sets.</param>
    internal void ConfigureConnection(ZabbixConnectionSetting setting);
}
