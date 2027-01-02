// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets metric points an application sent through OpenTelemetry (<c>apmmetric.get</c>, Zabbix 8.0 and later).</para>
/// <para type="description">
/// Narrowed by service, metric and kind of metric.
/// The window is the last hour unless <c>-From</c> and <c>-Till</c> say otherwise, and the records come oldest first.
/// Attributes, a search and another order go through <c>-Filter</c>, which then is the whole selection.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxApmMetric", DefaultParameterSetName = ByWindow, SupportsPaging = true)]
[OutputType(typeof(ZabbixApmMetric))]
public sealed class GetZbxApmMetricCommand : ZabbixApmGetCmdlet<ZabbixApmMetric, ZabbixApmMetricGetParameters>
{
    /// <summary>The metrics, by their exact names (<c>http.server.request.duration</c>).</summary>
    [Parameter(Position = 0, ParameterSetName = ByWindow)]
    [ValidateNotNullOrEmpty]
    public string[]? MetricName { get; set; }

    /// <summary>The kinds of metric.</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ValidateNotNullOrEmpty]
    public ZabbixApmMetricType[]? Type { get; set; }

    /// <summary>The full selection, as <c>apmmetric.get</c>'s own parameters: a typed record, or a hashtable that casts to it, its keys the record's property names or the API's own field names. Its window, <c>TimeFrom</c> and <c>TimeTo</c>, is required.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ByFilter)]
    public override ZabbixApmMetricGetParameters? Filter { get; set; }

    /// <inheritdoc/>
    private protected override ZabbixApmMetricGetParameters Selection(DateTimeOffset from, DateTimeOffset till, int? limit)
    {
        var query = ZabbixClient.ApmMetrics.Where(m => m.Timestamp >= from && m.Timestamp < till).OrderBy(m => m.TimeUnix);
        if (ServiceName is not null) query = query.Where(m => m.ServiceName.In(ServiceName));
        if (MetricName is not null) query = query.Where(m => m.MetricName.In(MetricName));
        if (Type is not null) query = query.Where(m => m.Types.In(Type));
        return (limit is { } most ? query.Take(most) : query).ToParameters()!;
    }

    /// <inheritdoc/>
    private protected override Task<IReadOnlyList<ZabbixApmMetric>> ReadAsync(ZabbixApmMetricGetParameters parameters, CancellationToken cancellationToken)
        => ZabbixClient.ApmMetrics.ListAsync(parameters, cancellationToken);
}
