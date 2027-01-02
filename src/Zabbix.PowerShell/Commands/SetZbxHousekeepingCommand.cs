// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Updates the server's housekeeping settings (<c>housekeeping.update</c>).</para>
/// </summary>
[Cmdlet(VerbsCommon.Set, "ZbxHousekeeping", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(ZabbixHousekeepingSettings))]
public sealed class SetZbxHousekeepingCommand : ZabbixSingletonSetCmdlet<ZabbixHousekeepingUpdateRequest>
{
    /// <summary>Whether events are removed by an age (<c>hk_events_mode</c>).</summary>
    [Parameter] public bool? HousekeepingEventsEnabled { get; set; }

    /// <summary>How long trigger events are kept, e.g. <c>365d</c> (<c>hk_events_trigger</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingEventsTrigger { get; set; }

    /// <summary>How long service events are kept (<c>hk_events_service</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingEventsService { get; set; }

    /// <summary>How long internal events are kept (<c>hk_events_internal</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingEventsInternal { get; set; }

    /// <summary>How long discovery events are kept (<c>hk_events_discovery</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingEventsDiscovery { get; set; }

    /// <summary>How long autoregistration events are kept (<c>hk_events_autoreg</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingEventsAutoregistration { get; set; }

    /// <summary>Whether old service data is removed by an age (<c>hk_services_mode</c>).</summary>
    [Parameter] public bool? HousekeepingServicesEnabled { get; set; }

    /// <summary>How long service data is kept (<c>hk_services</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingServices { get; set; }

    /// <summary>Whether the audit log is removed by an age (<c>hk_audit_mode</c>).</summary>
    [Parameter] public bool? HousekeepingAuditEnabled { get; set; }

    /// <summary>How long the audit log is kept (<c>hk_audit</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingAudit { get; set; }

    /// <summary>Whether old user sessions are removed by an age (<c>hk_sessions_mode</c>).</summary>
    [Parameter] public bool? HousekeepingSessionsEnabled { get; set; }

    /// <summary>How long user sessions are kept (<c>hk_sessions</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingSessions { get; set; }

    /// <summary>Whether history is removed by an age (<c>hk_history_mode</c>).</summary>
    [Parameter] public bool? HousekeepingHistoryEnabled { get; set; }

    /// <summary>Whether every item uses the global history period, rather than its own (<c>hk_history_global</c>).</summary>
    [Parameter] public bool? OverrideItemHistoryPeriod { get; set; }

    /// <summary>The global history period (<c>hk_history</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingHistory { get; set; }

    /// <summary>Whether trends are removed by an age (<c>hk_trends_mode</c>).</summary>
    [Parameter] public bool? HousekeepingTrendsEnabled { get; set; }

    /// <summary>Whether every item uses the global trend period, rather than its own (<c>hk_trends_global</c>).</summary>
    [Parameter] public bool? OverrideItemTrendPeriod { get; set; }

    /// <summary>The global trend period (<c>hk_trends</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HousekeepingTrends { get; set; }

    /// <summary>Whether history/trend compression is enabled (<c>compression_status</c>).</summary>
    [Parameter] public bool? CompressionEnabled { get; set; }

    /// <summary>How old data must be before it is compressed (<c>compress_older</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? CompressOlder { get; set; }

    /// <inheritdoc/>
    private protected override string Subject => "the housekeeping settings";

    /// <inheritdoc/>
    private protected override ZabbixHousekeepingUpdateRequest BuildRequest() => new()
    {
        HousekeepingEventsEnabled = HousekeepingEventsEnabled,
        HousekeepingEventsTrigger = HousekeepingEventsTrigger,
        HousekeepingEventsService = HousekeepingEventsService,
        HousekeepingEventsInternal = HousekeepingEventsInternal,
        HousekeepingEventsDiscovery = HousekeepingEventsDiscovery,
        HousekeepingEventsAutoregistration = HousekeepingEventsAutoregistration,
        HousekeepingServicesEnabled = HousekeepingServicesEnabled,
        HousekeepingServices = HousekeepingServices,
        HousekeepingAuditEnabled = HousekeepingAuditEnabled,
        HousekeepingAudit = HousekeepingAudit,
        HousekeepingSessionsEnabled = HousekeepingSessionsEnabled,
        HousekeepingSessions = HousekeepingSessions,
        HousekeepingHistoryEnabled = HousekeepingHistoryEnabled,
        OverrideItemHistoryPeriod = OverrideItemHistoryPeriod,
        HousekeepingHistory = HousekeepingHistory,
        HousekeepingTrendsEnabled = HousekeepingTrendsEnabled,
        OverrideItemTrendPeriod = OverrideItemTrendPeriod,
        HousekeepingTrends = HousekeepingTrends,
        CompressionEnabled = CompressionEnabled,
        CompressOlder = CompressOlder,
    };

    /// <inheritdoc/>
    private protected override async Task<object?> UpdateAsync(ZabbixClient client, ZabbixHousekeepingUpdateRequest request, CancellationToken cancellationToken)
        => await client.Housekeeping.UpdateAsync(request, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    private protected override async Task<object?> GetAsync(CancellationToken cancellationToken)
        => await ZabbixClient.Housekeeping.GetAsync(cancellationToken).ConfigureAwait(false);
}
