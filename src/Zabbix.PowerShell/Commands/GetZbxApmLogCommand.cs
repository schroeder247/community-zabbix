// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets log records an application sent through OpenTelemetry (<c>apmlog.get</c>, Zabbix 8.0 and later).</para>
/// <para type="description">
/// Of a trace piped or named by <c>-TraceId</c>, or of every trace, narrowed by service and severity.
/// The window is the last hour unless <c>-From</c> and <c>-Till</c> say otherwise, or any time for a trace or a span named by id, and the records come oldest first.
/// Attributes, a search and another order go through <c>-Filter</c>, which then is the whole selection.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxApmLog", DefaultParameterSetName = ByWindow, SupportsPaging = true)]
[OutputType(typeof(ZabbixApmLog))]
public sealed class GetZbxApmLogCommand : ZabbixApmGetCmdlet<ZabbixApmLog, ZabbixApmLogGetParameters>
{
    /// <summary>The traces, by id: 32 hexadecimal digits. A piped trace, span or log record gives its own.</summary>
    [Parameter(Position = 0, ParameterSetName = ByWindow, ValueFromPipelineByPropertyName = true)]
    [ZabbixHexId<ActivityTraceId>]
    [ValidateNotNullOrEmpty]
    public ActivityTraceId[]? TraceId { get; set; }

    /// <summary>The spans, by id: 16 hexadecimal digits.</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ZabbixHexId<ActivitySpanId>]
    [ValidateNotNullOrEmpty]
    public ActivitySpanId[]? SpanId { get; set; }

    /// <summary>The severities, by OpenTelemetry's number: 1 to 4 trace, 5 to 8 debug, 9 to 12 information, 13 to 16 warning, 17 to 20 error, 21 to 24 fatal.</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ValidateRange(0, 24)]
    [ValidateNotNullOrEmpty]
    public int[]? SeverityNumber { get; set; }

    /// <summary>The full selection, as <c>apmlog.get</c>'s own parameters: a typed record, or a hashtable that casts to it, its keys the record's property names or the API's own field names. Its window, <c>TimeFrom</c> and <c>TimeTo</c>, is required.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ByFilter)]
    public override ZabbixApmLogGetParameters? Filter { get; set; }

    /// <inheritdoc/>
    private protected override bool NamesRecords => TraceId is not null || SpanId is not null;

    /// <inheritdoc/>
    private protected override ZabbixApmLogGetParameters Selection(DateTimeOffset from, DateTimeOffset till, int? limit)
    {
        var query = ZabbixClient.ApmLogs.Where(l => l.Timestamp >= from && l.Timestamp < till).OrderBy(l => l.Timestamp);
        if (ServiceName is not null) query = query.Where(l => l.ServiceName.In(ServiceName));
        if (TraceId is not null) query = query.Where(l => l.TraceId.In(TraceId));
        if (SpanId is not null) query = query.Where(l => l.SpanId.In(SpanId));
        if (SeverityNumber is not null) query = query.Where(l => l.SeverityNumber.In(SeverityNumber));
        return (limit is { } most ? query.Take(most) : query).ToParameters()!;
    }

    /// <inheritdoc/>
    private protected override Task<IReadOnlyList<ZabbixApmLog>> ReadAsync(ZabbixApmLogGetParameters parameters, CancellationToken cancellationToken)
        => ZabbixClient.ApmLogs.ListAsync(parameters, cancellationToken);
}
