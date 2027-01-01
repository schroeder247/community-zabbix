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
    /// <summary>The SLA to report on: its name, its id, or the object <c>Get-ZbxSla</c> writes.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Id")]
    [ZabbixReference<ZabbixSla>]
    [ZabbixCompleter<ZabbixSla>]
    public ZabbixReference<ZabbixSla>? Sla { get; set; }

    /// <summary>The period's start (<c>period_from</c>): a date and time, or Unix seconds; the SLA's own reporting period when omitted.</summary>
    [Parameter]
    [ZabbixClock]
    public DateTimeOffset? From { get; set; }

    /// <summary>The period's end (<c>period_to</c>): a date and time, or Unix seconds.</summary>
    [Parameter]
    [ZabbixClock]
    public DateTimeOffset? Till { get; set; }

    /// <summary>How many periods to report.</summary>
    [Parameter]
    public int? Periods { get; set; }

    /// <summary>The services to report on: ids, names or objects (e.g. from <c>Get-ZbxService</c>); every service under the SLA when omitted.</summary>
    [Parameter]
    [Alias("ServiceId")]
    [ZabbixReference<ZabbixService>]
    [ZabbixCompleter<ZabbixService>]
    public ZabbixReference<ZabbixService>[]? Service { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        Progress.Select(Service?.Length ?? 0);
        if (TryRun(async cancellationToken =>
            {
                IReadOnlyList<ulong> ids = await ResolveAsync([Sla!], cancellationToken).ConfigureAwait(false);
                if (ids.Count == 0) return null;
                // A service that names nothing, or several, is the one error, and no report is read for the others.
                IReadOnlyList<ulong>? services = Service is null ? null : await ResolveFieldAsync(Service, nameof(Service), cancellationToken).ConfigureAwait(false);
                var request = new ZabbixSlaGetSliRequest
                {
                    SlaId = ids[0],
                    PeriodFrom = From,
                    PeriodTo = Till,
                    Periods = Periods,
                    ServiceIds = services is null ? null : [.. services.Select(ZabbixServiceId.FromUInt64)],
                };
                return await ZabbixClient.Slas.GetSliAsync(request, cancellationToken).ConfigureAwait(false);
            }, out ZabbixSliReport? result, Sla) && result is not null)
        {
            WriteResult(result);
        }
    }
}
