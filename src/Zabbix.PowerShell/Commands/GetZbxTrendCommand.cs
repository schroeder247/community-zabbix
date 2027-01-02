// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets hourly trend records (<c>trend.get</c>): the min/avg/max Zabbix keeps once raw history ages out.</para>
/// <para type="description">
/// For the items in <c>-Item</c> (ids, names or objects; every item when omitted), within the <c>-From</c> to
/// <c>-Till</c> window (unbounded on a side that is omitted); <c>-First</c> and <c>-Skip</c> page the records. There
/// is no <c>-Filter</c> or search selection.
/// </para>
/// </summary>
/// <remarks>
/// Hand-written: <c>ZabbixTrendGetParameters</c> has neither <c>filter</c> nor <c>search</c> (only <c>itemids</c> and
/// the <c>time_from</c>/<c>time_till</c> window), so it cannot implement <see cref="IZabbixGetParameters"/>.
/// <c>trend.get</c> itself does not require <c>itemids</c> (<c>CTrend.php</c>: <c>API_ALLOW_NULL</c>,
/// default <see langword="null"/>).
/// </remarks>
[Cmdlet(VerbsCommon.Get, "ZbxTrend", SupportsPaging = true)]
[OutputType(typeof(ZabbixTrendRecord))]
public sealed class GetZbxTrendCommand : ZabbixServerCmdlet
{
    /// <summary>The items to get trends for: ids, names or objects (e.g. from Get-ZbxItem), also piped; every item's trends when omitted.</summary>
    /// <remarks>
    /// <c>trend.get</c> requires no <c>itemids</c>. By value too, so a piped id or name selects as it does on
    /// <c>Get-ZbxHistory</c>, whose <c>-Item</c> this is.
    /// </remarks>
    [Parameter(Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [Alias("ItemId")]
    [ZabbixReference<ZabbixItem>(PipelineProperty = nameof(Item))]
    [ZabbixCompleter<ZabbixItem>]
    public ZabbixReference<ZabbixItem>[]? Item { get; set; }

    /// <summary>The window's start; every trend up to <c>-Till</c> when omitted.</summary>
    [Parameter]
    [ZabbixClock]
    public DateTimeOffset? From { get; set; }

    /// <summary>The window's end; every trend from <c>-From</c> onward when omitted.</summary>
    [Parameter]
    [ZabbixClock]
    public DateTimeOffset? Till { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (Paging.Exhausted) return;

        // Every item's trends only when -Item is not given at all: one given $null, an empty name or 0 (a row whose ItemId
        // cell is empty, a variable that held no item) names none, and reading without it would read every trend.
        if (Item is null && (MyInvocation.ExpectingInput || MyInvocation.BoundParameters.ContainsKey(nameof(Item))))
        {
            if (!MyInvocation.ExpectingInput)
            {
                ThrowTerminatingError(ZabbixErrors.From(new ZabbixParameterException("ZabbixReferenceEmpty", nameof(Item),
                    "-Item was given $null, an empty name or 0, which names no item: leave -Item out to read every item's trends."), null));
            }
            WriteError(new ErrorRecord(new ParameterBindingException("The input object cannot be bound to any parameter of the command: it names no item."),
                ZabbixPipedRecord.EngineInputNotBound, ErrorCategory.InvalidArgument, null));
            return;
        }
        TryRun(async cancellationToken =>
        {
            IReadOnlyList<ulong>? ids = Item is null ? null : await ResolveAsync(Item, cancellationToken).ConfigureAwait(false);
            if (ids is { Count: 0 }) return (IReadOnlyList<ZabbixTrendRecord>)[];
            var query = ids is null ? ZabbixClient.Trends.AsQuery() : ZabbixClient.Trends.Where(t => t.ItemId.In([.. ids]));
            if (From is { } start)
            {
                var from = DateTimeOffset.FromUnixTimeSeconds(start.ToUnixTimeSeconds());      // the whole second it falls in
                query = query.Where(t => t.Clock >= from);
            }
            if (Till is { } till) query = query.Where(t => t.Clock <= till);
            if (Paging.Limit is { } limit) query = query.Take(limit);
            return await NamedAsync(await query.ToListAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }, out IReadOnlyList<ZabbixTrendRecord>? trends, Item);
        if (trends is not null) WritePaged(trends);
    }
}
