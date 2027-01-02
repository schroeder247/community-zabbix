// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets spans, the timed operations of an application's traces (<c>apmspan.get</c>, Zabbix 8.0 and later).</para>
/// <para type="description">
/// Of a trace piped or named by <c>-TraceId</c>, or of every trace, narrowed by service, operation and duration.
/// The window is the last hour unless <c>-From</c> and <c>-Till</c> say otherwise, or any time for a trace or a span named by id, and the records come oldest first.
/// Attributes, a search and another order go through <c>-Filter</c>, which then is the whole selection.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxApmSpan", DefaultParameterSetName = ByWindow, SupportsPaging = true)]
[OutputType(typeof(ZabbixApmSpan))]
public sealed class GetZbxApmSpanCommand : ZabbixApmGetCmdlet<ZabbixApmSpan, ZabbixApmSpanGetParameters>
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

    /// <summary>The spans whose children to read, by id.</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ZabbixHexId<ActivitySpanId>]
    [ValidateNotNullOrEmpty]
    public ActivitySpanId[]? ParentSpanId { get; set; }

    /// <summary>The operations, by the exact names of their spans.</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ValidateNotNullOrEmpty]
    public string[]? SpanName { get; set; }

    /// <summary>The shortest duration to read: a time span, a number of seconds, or Zabbix's time suffix (<c>'2s'</c>).</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ZabbixDuration]
    public TimeSpan? MinDuration { get; set; }

    /// <summary>The longest duration to read, as <c>-MinDuration</c> takes it.</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ZabbixDuration]
    public TimeSpan? MaxDuration { get; set; }

    /// <summary>The full selection, as <c>apmspan.get</c>'s own parameters: a typed record, or a hashtable that casts to it, its keys the record's property names or the API's own field names. Its window, <c>TimeFrom</c> and <c>TimeTo</c>, is required.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ByFilter)]
    public override ZabbixApmSpanGetParameters? Filter { get; set; }

    /// <inheritdoc/>
    private protected override bool NamesRecords => TraceId is not null || SpanId is not null;

    /// <inheritdoc/>
    private protected override ZabbixApmSpanGetParameters Selection(DateTimeOffset from, DateTimeOffset till, int? limit)
    {
        var query = ZabbixClient.ApmSpans.Where(s => s.Timestamp >= from && s.Timestamp < till).OrderBy(s => s.Timestamp);
        if (ServiceName is not null) query = query.Where(s => s.ServiceName.In(ServiceName));
        if (TraceId is not null) query = query.Where(s => s.TraceId.In(TraceId));
        if (SpanId is not null) query = query.Where(s => s.SpanId.In(SpanId));
        if (ParentSpanId is not null) query = query.Where(s => s.ParentSpanId.In(ParentSpanId));
        if (SpanName is not null) query = query.Where(s => s.SpanName.In(SpanName));
        if (MinDuration is { } shortest) query = query.Where(s => s.Duration >= shortest);
        if (MaxDuration is { } longest) query = query.Where(s => s.Duration <= longest);
        return (limit is { } most ? query.Take(most) : query).ToParameters()!;
    }

    /// <inheritdoc/>
    private protected override Task<IReadOnlyList<ZabbixApmSpan>> ReadAsync(ZabbixApmSpanGetParameters parameters, CancellationToken cancellationToken)
        => ZabbixClient.ApmSpans.ListAsync(parameters, cancellationToken);
}
