// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
//
// What src/Zabbix.Generator would emit for event.get and alert.get: their parameters beyond filter and search, each
// typed from schema/zabbix-api.json and, for a range's bounds, from the reviewed overlay (ADR 0032, section 9).
namespace Community.Zabbix.Prototype;

public enum ZabbixEventSource { Triggers = 0, Discovery = 1, Autoregistration = 2, Internal = 3, Services = 4 }

public sealed record ZabbixEvent : IZabbixRecord
{
    public ulong EventId { get; init; }
    public DateTimeOffset Clock { get; init; }
    public string Name { get; init; } = "";
    public ZabbixSeverity Severity { get; init; }

    public static IReadOnlyDictionary<string, string> WireNames { get; } = new Dictionary<string, string>
    {
        [nameof(EventId)] = "eventid", [nameof(Clock)] = "clock", [nameof(Name)] = "name", [nameof(Severity)] = "severity",
    };
}

public sealed class ZabbixEventWhere
{
    internal static readonly ZabbixEventWhere Instance = new();
    private ZabbixEventWhere() { }

    /// <summary><c>eventid_from</c>, <c>eventid_till</c>: <c>e.eventid&gt;=</c>, <c>&lt;=</c> (CEvent.php 451, 456).</summary>
    public ZabbixRangeField<ZabbixEvent, ulong> EventId { get; } = new("eventid_from", ZabbixBound.Inclusive, "eventid_till", ZabbixBound.Inclusive, Whole.Id);
    /// <summary><c>time_from</c>, <c>time_till</c>: <c>e.clock&gt;=</c>, <c>&lt;=</c> (CEvent.php 441, 446).</summary>
    public ZabbixRangeField<ZabbixEvent, DateTimeOffset> Clock { get; } = new("time_from", ZabbixBound.Inclusive, "time_till", ZabbixBound.Inclusive, Whole.Seconds);
    /// <summary><c>source</c>: one value.</summary>
    public ZabbixValueField<ZabbixEvent, ZabbixEventSource> Source { get; } = new("source");
    /// <summary><c>severities</c>.</summary>
    public ZabbixListField<ZabbixEvent, ZabbixSeverity> Severity { get; } = new("severities");
    /// <summary><c>hostids</c>: the event's host is one of these.</summary>
    public ZabbixListField<ZabbixEvent, ulong> HostId { get; } = new("hostids");
    /// <summary><c>acknowledged</c>, read both ways (CEvent.php).</summary>
    public ZabbixSwitch<ZabbixEvent> Acknowledged { get; } = new("acknowledged");
    /// <summary><c>tags</c> with <c>evaltype</c>.</summary>
    public ZabbixTagsField<ZabbixEvent> Tags { get; } = new("tags", "evaltype");
    /// <summary><c>name</c>: search (event.get's one searchable field).</summary>
    public ZabbixSearchField<ZabbixEvent> Name { get; } = new("name");
}

public sealed class ZabbixEventSort
{
    internal static readonly ZabbixEventSort Instance = new();
    private ZabbixEventSort() { }

    public ZabbixSortField<ZabbixEvent> EventId { get; } = new("eventid");
    public ZabbixSortField<ZabbixEvent> Clock { get; } = new("clock");
}

public sealed class ZabbixEventsClient(IZabbixGetExecutor<ZabbixEvent> executor)
    : ZabbixQueryRoot<ZabbixEvent, ZabbixEventWhere, ZabbixEventSort>(executor, ZabbixEventWhere.Instance, ZabbixEventSort.Instance);

public sealed record ZabbixAlert : IZabbixRecord
{
    public ulong AlertId { get; init; }
    public DateTimeOffset Clock { get; init; }

    public static IReadOnlyDictionary<string, string> WireNames { get; } = new Dictionary<string, string> { [nameof(AlertId)] = "alertid", [nameof(Clock)] = "clock" };
}

public sealed class ZabbixAlertWhere
{
    internal static readonly ZabbixAlertWhere Instance = new();
    private ZabbixAlertWhere() { }

    /// <summary><c>time_from</c>, <c>time_till</c>: strict, <c>a.clock&gt;</c>, <c>&lt;</c> (CAlert.php 324, 329).</summary>
    public ZabbixRangeField<ZabbixAlert, DateTimeOffset> Clock { get; } = new("time_from", ZabbixBound.Exclusive, "time_till", ZabbixBound.Exclusive, Whole.Seconds);
}

public sealed class ZabbixAlertSort
{
    internal static readonly ZabbixAlertSort Instance = new();
    private ZabbixAlertSort() { }

    public ZabbixSortField<ZabbixAlert> Clock { get; } = new("clock");
}

public sealed class ZabbixAlertsClient(IZabbixGetExecutor<ZabbixAlert> executor)
    : ZabbixQueryRoot<ZabbixAlert, ZabbixAlertWhere, ZabbixAlertSort>(executor, ZabbixAlertWhere.Instance, ZabbixAlertSort.Instance);
