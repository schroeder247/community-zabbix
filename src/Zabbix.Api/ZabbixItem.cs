// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>What <c>item.get</c> adds to an item on request and what the tree reads off it.</summary>
public sealed partial record ZabbixItem : IZabbixFrontendPage
{
    /// <summary>
    /// The technical name of the item's host, when <c>selectHosts</c> included <c>host</c>; <see langword="null"/> otherwise
    /// (the id is <see cref="HostId"/>, never passed off as a name). A query's <c>Select</c> that reads it asks for it.
    /// </summary>
    [JsonIgnore]
    public string? HostName => Hosts is [{ HostName: { } host }, ..] ? host : null;

    /// <inheritdoc/>
    ZabbixPageTarget IZabbixFrontendPage.ToPageTarget()
        => new(ZabbixPageKind.Item, ItemId?.Value, Name)
        {
            HostId = HostId?.Value ?? ZabbixPageTarget.OnlyHost(Hosts)?.HostId?.Value,
            Context = ZabbixPageTarget.ContextOf(Hosts),
        };
}
