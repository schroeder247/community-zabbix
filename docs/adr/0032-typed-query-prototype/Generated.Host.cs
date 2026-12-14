// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
//
// What src/Zabbix.Generator would emit for host.get, written by hand for the sketch. The generator already knows
// every input: HostGetParameters' "filterable", "searchable" and "sortable" lists in schema/zabbix-api.json, and each
// field's kind on the Host record. A field in both lists is a ZabbixTextField, in one a ZabbixFilterField or a
// ZabbixSearchField; a secret is never a condition (as ConditionMembers already rules).
namespace Community.Zabbix.Prototype;

public enum ZabbixHostStatus { Monitored = 0, Unmonitored = 1 }

/// <summary>Stand-in for the generated read record (a handful of its fields).</summary>
public sealed record ZabbixHost : IZabbixRecord
{
    public ulong HostId { get; init; }
    public string TechnicalName { get; init; } = "";
    public string VisibleName { get; init; } = "";
    public ZabbixHostStatus Status { get; init; }
    public string Description { get; init; } = "";

    public static IReadOnlyDictionary<string, string> WireNames { get; } = new Dictionary<string, string>
    {
        [nameof(HostId)] = "hostid",
        [nameof(TechnicalName)] = "host",
        [nameof(VisibleName)] = "name",
        [nameof(Status)] = "status",
        [nameof(Description)] = "description",
    };
}

/// <summary>What <c>host.get</c> can filter and search: the parameter of a host query's <c>Where</c>.</summary>
public sealed class ZabbixHostWhere
{
    internal static readonly ZabbixHostWhere Instance = new();
    private ZabbixHostWhere() { }

    /// <summary><c>hostid</c>: filter.</summary>
    public ZabbixFilterField<ZabbixHost, ulong> HostId { get; } = new("hostid");
    /// <summary><c>host</c>: filter and search.</summary>
    public ZabbixTextField<ZabbixHost> TechnicalName { get; } = new("host");
    /// <summary><c>name</c>: filter and search.</summary>
    public ZabbixTextField<ZabbixHost> VisibleName { get; } = new("name");
    /// <summary><c>status</c>: filter.</summary>
    public ZabbixFilterField<ZabbixHost, ZabbixHostStatus> Status { get; } = new("status");
    /// <summary><c>description</c>: search only (not in host.get's filterable list).</summary>
    public ZabbixSearchField<ZabbixHost> Description { get; } = new("description");
}

/// <summary>What <c>host.get</c> can sort by: the parameter of a host query's <c>OrderBy</c>.</summary>
public sealed class ZabbixHostSort
{
    internal static readonly ZabbixHostSort Instance = new();
    private ZabbixHostSort() { }

    public ZabbixSortField<ZabbixHost> HostId { get; } = new("hostid");
    public ZabbixSortField<ZabbixHost> TechnicalName { get; } = new("host");
    public ZabbixSortField<ZabbixHost> VisibleName { get; } = new("name");
    public ZabbixSortField<ZabbixHost> Status { get; } = new("status");
}

/// <summary>
/// Stand-in for the generated <c>ZabbixHostsClient</c> (<c>zabbix.Hosts</c>). The query methods sit on the client, so
/// <c>from h in zabbix.Hosts</c> needs no <c>Query()</c> or <c>AsQueryable()</c> step.
/// </summary>
public sealed class ZabbixHostsClient(IZabbixGetExecutor<ZabbixHost> executor)
{
    private ZabbixQuery<ZabbixHost, ZabbixHostWhere, ZabbixHostSort> Query() => new(executor, ZabbixHostWhere.Instance, ZabbixHostSort.Instance);

    public ZabbixQuery<ZabbixHost, ZabbixHostWhere, ZabbixHostSort> Where(Func<ZabbixHostWhere, ZabbixCondition<ZabbixHost>> predicate) => Query().Where(predicate);
    public ZabbixQuery<ZabbixHost, ZabbixHostWhere, ZabbixHostSort> OrderBy(Func<ZabbixHostSort, ZabbixSortField<ZabbixHost>> field) => Query().OrderBy(field);
    public ZabbixQuery<ZabbixHost, ZabbixHostWhere, ZabbixHostSort> OrderByDescending(Func<ZabbixHostSort, ZabbixSortField<ZabbixHost>> field) => Query().OrderByDescending(field);
    public ZabbixQuery<ZabbixHost, ZabbixHostWhere, ZabbixHostSort> Take(int count) => Query().Take(count);
    public ZabbixProjection<ZabbixHost, TResult> Select<TResult>(System.Linq.Expressions.Expression<Func<ZabbixHost, TResult>> selector) => Query().Select(selector);
}
