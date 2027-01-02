// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets traces, each a request an application served, with its root span (<c>apmtrace.get</c>, Zabbix 8.0 and later).</para>
/// <para type="description">
/// Narrowed by service, operation and duration. Pipe a trace to <c>Get-ZbxApmSpan</c> or <c>Get-ZbxApmLog</c> for what happened in it.
/// The window is the last hour unless <c>-From</c> and <c>-Till</c> say otherwise, or any time for traces named by id, and the records come oldest first.
/// Attributes, a search and another order go through <c>-Filter</c>, which then is the whole selection.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxApmTrace", DefaultParameterSetName = ByWindow, SupportsPaging = true)]
[OutputType(typeof(ZabbixApmTrace))]
public sealed class GetZbxApmTraceCommand : ZabbixApmGetCmdlet<ZabbixApmTrace, ZabbixApmTraceGetParameters>
{
    /// <summary>The traces, by id: 32 hexadecimal digits. A piped trace, span or log record gives its own.</summary>
    [Parameter(Position = 0, ParameterSetName = ByWindow, ValueFromPipelineByPropertyName = true)]
    [ZabbixHexId<ActivityTraceId>]
    [ValidateNotNullOrEmpty]
    public ActivityTraceId[]? TraceId { get; set; }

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

    /// <summary>The full selection, as <c>apmtrace.get</c>'s own parameters: a typed record, or a hashtable that casts to it, its keys the record's property names or the API's own field names. Its window, <c>TimeFrom</c> and <c>TimeTo</c>, is required.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ByFilter)]
    public override ZabbixApmTraceGetParameters? Filter { get; set; }

    /// <inheritdoc/>
    private protected override bool NamesRecords => TraceId is not null;

    /// <inheritdoc/>
    private protected override ZabbixApmTraceGetParameters Selection(DateTimeOffset from, DateTimeOffset till, int? limit)
    {
        var query = ZabbixClient.ApmTraces.Where(t => t.Timestamp >= from && t.Timestamp < till).OrderBy(t => t.Timestamp);
        if (ServiceName is not null) query = query.Where(t => t.ServiceName.In(ServiceName));
        if (TraceId is not null) query = query.Where(t => t.TraceId.In(TraceId));
        if (SpanName is not null) query = query.Where(t => t.SpanName.In(SpanName));
        if (MinDuration is { } shortest) query = query.Where(t => t.Duration >= shortest);
        if (MaxDuration is { } longest) query = query.Where(t => t.Duration <= longest);
        return (limit is { } most ? query.Take(most) : query).ToParameters()!;
    }

    /// <inheritdoc/>
    private protected override Task<IReadOnlyList<ZabbixApmTrace>> ReadAsync(ZabbixApmTraceGetParameters parameters, CancellationToken cancellationToken)
        => ZabbixClient.ApmTraces.ListAsync(parameters, cancellationToken);
}
