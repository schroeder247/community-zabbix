// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

namespace DatabaseExplorer;

// The Zabbix tables the queries read, one class each, with only the columns they need. A column
// left out is never read, so the secrets some of these tables hold (a host's pre-shared key, an
// item's password) stay in the database.

/// <summary>
/// The <c>flags</c> column of hosts and items: what low-level discovery has to do with the row.
/// </summary>
[Flags]
public enum DiscoveryRole
{
    /// <summary>A person or the API created an ordinary host or item.</summary>
    None = 0,

    /// <summary>A discovery rule, which the <c>items</c> table holds too.</summary>
    Rule = 1,

    /// <summary>A prototype, which discovery makes hosts or items from.</summary>
    Prototype = 2,

    /// <summary>Discovery created it.</summary>
    Discovered = 4,
}

/// <summary>A row of <c>hosts</c>, which holds templates and host prototypes too.</summary>
public sealed class HostRow
{
    public ZabbixHostId HostId { get; init; }

    /// <summary>The technical name.</summary>
    public required string HostName { get; init; }

    public ZabbixHostStatus Status { get; init; }

    public DiscoveryRole Discovery { get; init; }
}

/// <summary>A row of <c>items</c>, which holds discovery rules and prototypes too.</summary>
public sealed class ItemRow
{
    public ZabbixItemId ItemId { get; init; }

    public ZabbixHostId HostId { get; init; }

    public HostRow Host { get; init; } = null!;

    public required string Key { get; init; }

    public required string Delay { get; init; }

    /// <summary>How long values are kept, or <c>0</c> to keep none.</summary>
    public required string HistoryPeriod { get; init; }

    public ZabbixItemValueType ValueType { get; init; }

    public ZabbixItemStatus Status { get; init; }

    public DiscoveryRole Discovery { get; init; }
}

/// <summary>
/// A row of any history table: they share these columns, which are the key, and differ in the
/// value's type.
/// </summary>
public sealed class HistoryRow
{
    public ZabbixItemId ItemId { get; init; }

    public DateTimeOffset Clock { get; init; }

    public int Nanoseconds { get; init; }
}

/// <summary>A row of <c>triggers</c>.</summary>
public sealed class TriggerRow
{
    public ZabbixTriggerId TriggerId { get; init; }

    public required string Name { get; init; }

    public ZabbixSeverity Severity { get; init; }
}

/// <summary>A row of <c>functions</c>: one item that one trigger's expression reads.</summary>
public sealed class FunctionRow
{
    public long FunctionId { get; init; }

    public ZabbixTriggerId TriggerId { get; init; }

    public ZabbixItemId ItemId { get; init; }

    public ItemRow Item { get; init; } = null!;
}

/// <summary>A row of <c>events</c>.</summary>
public sealed class EventRow
{
    public ZabbixEventId EventId { get; init; }

    public ZabbixEventSource Source { get; init; }

    /// <summary>What kind of object <see cref="ObjectId"/> numbers.</summary>
    public ZabbixEventObject ObjectKind { get; init; }

    public ulong ObjectId { get; init; }

    public DateTimeOffset Clock { get; init; }

    /// <summary>1 when a problem started, 0 when it was resolved.</summary>
    public int Value { get; init; }
}
