// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// What a count of the server's queue (<c>zabbix.stats</c> with <c>type: queue</c>) can state: how overdue an item is. The
/// server counts the items overdue by at least <c>from</c> and less than <c>to</c> seconds, so the query turns what you write
/// into those whole seconds.
/// </summary>
/// <remarks>The parameter of <see cref="ZabbixQueue.Where"/>; a query reaches it, never a caller.</remarks>
public sealed class ZabbixQueueWhere
{
    private ZabbixQueueWhere()
    {
    }

    /// <summary>The one view, which every queue query shares.</summary>
    internal static ZabbixQueueWhere Instance { get; } = new();

    /// <summary>How long past its next check an item is: <c>&gt;=</c>, <c>&gt;</c>, <c>&lt;</c>, <c>&lt;=</c> and <c>Between</c>, sent as <c>from</c> and <c>to</c>.</summary>
    public ZabbixRangeField<ZabbixQueuedItem, TimeSpan> Delay { get; } = new("from", true, "to", false);
}
