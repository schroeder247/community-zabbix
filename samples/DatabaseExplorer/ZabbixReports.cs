// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

namespace DatabaseExplorer;

/// <summary>What one table takes on disk, with its indexes.</summary>
public sealed class TableSize
{
    public required string Table { get; init; }

    public long Bytes { get; init; }

    /// <summary>
    /// The planner's estimate, which costs nothing to read. A count would scan the table.
    /// </summary>
    public long EstimatedRows { get; init; }
}

/// <summary>How many values an item stored.</summary>
public sealed class ItemVolume
{
    public ZabbixItemId ItemId { get; init; }

    public required string HostName { get; init; }

    public required string Key { get; init; }

    public required string Delay { get; init; }

    public ZabbixItemValueType ValueType { get; init; }

    public int Values { get; init; }
}

/// <summary>How many problems a trigger started.</summary>
public sealed class TriggerNoise
{
    public ZabbixTriggerId TriggerId { get; init; }

    /// <summary>The host, or the first by name when the trigger reads several.</summary>
    public string? HostName { get; init; }

    public required string Name { get; init; }

    public ZabbixSeverity Severity { get; init; }

    public int Problems { get; init; }

    public DateTimeOffset LastProblem { get; init; }
}
