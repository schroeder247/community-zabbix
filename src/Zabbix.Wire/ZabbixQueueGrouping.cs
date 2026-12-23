// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>What the server's queue overview (<c>queue.get</c>) counts by: item type or proxy.</summary>
/// <remarks>The parameter of <see cref="ZabbixQueue.CountByAsync"/>; a query reaches it, never a caller.</remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "A view's members are read off the lambda's parameter, q => q.Proxy: a static member can't be.")]
public sealed class ZabbixQueueGrouping
{
    private ZabbixQueueGrouping()
    {
    }

    /// <summary>The one view, which every queue query shares.</summary>
    internal static ZabbixQueueGrouping Instance { get; } = new();

    /// <summary>By item type: <c>type: overview</c>.</summary>
    public ZabbixQueueOverview ItemType => ZabbixQueueOverview.ByItemType;

    /// <summary>By proxy, 0 for the server itself: <c>type: overview by proxy</c>.</summary>
    public ZabbixQueueOverview Proxy => ZabbixQueueOverview.ByProxy;
}
