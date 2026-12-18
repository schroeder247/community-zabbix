// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets an SLA's SLI report (<c>sla.getsli</c>).</para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxSli")]
[OutputType(typeof(ZabbixSliReport))]
public sealed class GetZbxSliCommand : ZabbixServerCmdlet
{
    /// <summary>The SLA.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Id")]
    [ZabbixReference<ZabbixSla>]
    [ZabbixCompleter<ZabbixSla>]
    public ZabbixReference<ZabbixSla>? Sla { get; set; }

    /// <summary>The period's start, in Unix seconds; the SLA's own reporting period when omitted.</summary>
    [Parameter]
    [ZabbixClock]
    public DateTimeOffset? PeriodFrom { get; set; }

    /// <summary>The period's end, in Unix seconds.</summary>
    [Parameter]
    [ZabbixClock]
    public DateTimeOffset? PeriodTo { get; set; }

    /// <summary>How many periods to report.</summary>
    [Parameter]
    public int? Periods { get; set; }

    /// <summary>The services to report on; every service under the SLA when omitted.</summary>
    [Parameter]
    public ulong[]? ServiceId { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (TryRun(async cancellationToken =>
            {
                IReadOnlyList<ulong> ids = await ResolveAsync([Sla!], cancellationToken).ConfigureAwait(false);
                if (ids.Count == 0) return null;
                var request = new ZabbixSlaGetSliRequest
                {
                    SlaId = ids[0],
                    PeriodFrom = PeriodFrom,
                    PeriodTo = PeriodTo,
                    Periods = Periods,
                    ServiceIds = ZabbixIdValues.Ids<ZabbixServiceId>(ServiceId),
                };
                return await ZabbixClient.Slas.GetSliAsync(request, cancellationToken).ConfigureAwait(false);
            }, out ZabbixSliReport? result, Sla) && result is not null)
        {
            WriteObject(result);
        }
    }
}
