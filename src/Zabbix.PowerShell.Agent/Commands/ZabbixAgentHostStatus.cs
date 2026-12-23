// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Commands;

/// <summary>The host as the server sees it, with which of its items a local handler still answers.</summary>
public sealed record ZabbixAgentHostStatus
{
    /// <summary>Gets the host, as <c>host.get</c> answered.</summary>
    public required ZabbixHost Host { get; init; }

    /// <summary>Gets its items, each flagged with whether a local handler answers that key.</summary>
    public required IReadOnlyList<ZabbixAgentHostItemStatus> Items { get; init; }
}
