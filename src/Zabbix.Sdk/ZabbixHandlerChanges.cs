// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// What <see cref="ZabbixClientBuilderExtensions.WithProxy"/>, <see cref="ZabbixClientBuilderExtensions.WithClientCertificate"/>
/// and <see cref="ZabbixClientBuilderExtensions.ConfigureSocketsHttpHandler"/> change on a client's own
/// <see cref="SocketsHttpHandler"/>, as the client's named options: the primary handler applies each, in order, after the
/// SDK's settings. Code only, since a change is a delegate.
/// </summary>
internal sealed class ZabbixHandlerChanges
{
    /// <summary>The changes, in the order the verbs were called.</summary>
    public List<Action<SocketsHttpHandler>> Changes { get; } = [];
}
