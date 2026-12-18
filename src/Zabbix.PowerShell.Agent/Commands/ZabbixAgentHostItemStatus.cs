// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Commands;

/// <summary>One item of a <see cref="ZabbixAgentHostStatus"/>.</summary>
public sealed record ZabbixAgentHostItemStatus
{
    /// <summary>Gets the item's key.</summary>
    public required ZabbixItemKey Key { get; init; }

    /// <summary>Gets the item's id.</summary>
    public required ZabbixItemId ItemId { get; init; }

    /// <summary>Gets whether the session this status was read through answers this key.</summary>
    public required bool HasLocalHandler { get; init; }

    /// <summary>
    /// The key, marked when no local handler answers it: how the item reads where PowerShell shows it as a value, an
    /// element of <see cref="ZabbixAgentHostStatus.Items"/> in its table (<c>{agent.ping, app.queue (no handler)}</c>).
    /// The id stays on the record.
    /// </summary>
    /// <returns>The key's text, followed by <c>(no handler)</c> when <see cref="HasLocalHandler"/> is false.</returns>
    public override string ToString() => HasLocalHandler ? Key.ToString() : Key + " (no handler)";
}
