// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Commands;

/// <summary>One item of a <see cref="ZabbixAgentHostStatus"/>.</summary>
public sealed record ZabbixAgentHostItemStatus
{
    /// <summary>Gets the item's key.</summary>
    public required ZabbixItemKey Key { get; init; }

    /// <summary>Gets the item's id.</summary>
    public required ulong ItemId { get; init; }

    /// <summary>Gets whether the session this status was read through answers this key.</summary>
    public required bool HasLocalHandler { get; init; }
}
