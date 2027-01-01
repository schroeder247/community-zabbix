// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Asks the server or a proxy for diagnostic information about its own internal state (<c>task.create</c>, <c>ZBX_TM_DATA_TYPE_DIAGINFO</c>).</para>
/// <para type="description">
/// <c>-Section</c> selects what to report, every section when omitted, and <c>-Top</c> adds the busiest items, discovery
/// rules or media types of each. <c>-Proxy</c> asks a proxy instead of the server. Creates a task on the server, so it
/// supports <c>-WhatIf</c>/<c>-Confirm</c> (ConfirmImpact Low). Writes the created task, read back (<c>task.get</c>), whose
/// <c>Result</c> carries the report once the server has run it: pipe it to <c>Get-ZbxTask</c> to read it again.
/// </para>
/// </summary>
[Cmdlet(VerbsLifecycle.Invoke, "ZbxDiagnostic", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
[OutputType(typeof(ZabbixTaskRecord))]
public sealed class InvokeZbxDiagnosticCommand : ZabbixServerCmdlet
{
    /// <summary>The parts to report on: <c>HistoryCache</c>, <c>ValueCache</c>, <c>Preprocessing</c>, <c>Alerting</c> or <c>LowLevelDiscovery</c>; every one when omitted.</summary>
    [Parameter(Position = 0)]
    [ValidateNotNullOrEmpty]
    public ZabbixDiagnosticSection[] Section { get; set; } = Enum.GetValues<ZabbixDiagnosticSection>();

    /// <summary>Also lists this many of the busiest entries in each section: the items (or discovery rules) with the most values, the media types and sources with the most alerts.</summary>
    [Parameter]
    [ValidateRange(1, int.MaxValue)]
    public int? Top { get; set; }

    /// <summary>The proxy to ask, instead of the server: an id, a name, or the object from <c>Get-ZbxProxy</c>.</summary>
    [Parameter(ValueFromPipeline = true)]
    [Alias("ProxyId")]
    [ValidateNotNull]                                                                   // a $null names no proxy, and without one the server itself reports
    [ZabbixReference<ZabbixProxy>]
    [ZabbixCompleter<ZabbixProxy>]
    public ZabbixReference<ZabbixProxy>? Proxy { get; set; }

    /// <summary>Creates the task without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        // task.create writes a task row the server acts on: a change, so -WhatIf previews it (ConfirmImpact Low: it
        // reports, it alters nothing the server monitors, so it never prompts by default).
        if (!ShouldProcessUnlessForced(Proxy is null ? Connected.Name : $"proxy {Proxy.Name ?? Proxy.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "Create diagnostic task", Force)) return;
        if (!TryRun(async cancellationToken =>
        {
            ulong? proxyId = Proxy is null ? null : (await ResolveFieldAsync([Proxy], nameof(Proxy), cancellationToken).ConfigureAwait(false))[0];
            var request = new ZabbixTaskCreateRequest
            {
                Type = ZabbixTaskType.DiagnosticInformation,
                Request = Sections(),
                ProxyId = proxyId,
            };
            ZabbixTaskId taskId = await ZabbixClient.Tasks.CreateAsync(request, cancellationToken).ConfigureAwait(false);
            // The created task, read back since task.create answers only its id.
            return await ZabbixClient.Tasks.ListAsync(new ZabbixTaskGetParameters { TaskIds = [taskId] }, cancellationToken).ConfigureAwait(false);
        }, out IReadOnlyList<ZabbixTaskRecord>? created, Connected.Name)) return;
        foreach (ZabbixTaskRecord task in created) WriteResult(task);
    }

    // CTask::validateCreate makes task.create's request fields exclusive per type (diaginfo takes only the section
    // objects), and a section says its statistics or its lists: "extend" is every statistic it has.
    private ZabbixTaskRequest Sections()
    {
        bool Asked(ZabbixDiagnosticSection section) => Section.Contains(section);
        return new()
        {
            HistoryCache = !Asked(ZabbixDiagnosticSection.HistoryCache) ? null : new() { Statistics = ZabbixOutput.Extend, Top = Top is { } history ? new() { Values = history } : null },
            ValueCache = !Asked(ZabbixDiagnosticSection.ValueCache) ? null : new() { Statistics = ZabbixOutput.Extend, Top = Top is { } cached ? new() { Values = cached, RequestValues = cached } : null },
            Preprocessing = !Asked(ZabbixDiagnosticSection.Preprocessing) ? null : new() { Statistics = ZabbixOutput.Extend, Top = Top is { } queued ? new() { Values = queued } : null },
            Alerting = !Asked(ZabbixDiagnosticSection.Alerting) ? null : new() { Statistics = ZabbixOutput.Extend, Top = Top is { } alerts ? new() { MediaAlerts = alerts, SourceAlerts = alerts } : null },
            LowLevelDiscovery = !Asked(ZabbixDiagnosticSection.LowLevelDiscovery) ? null : new() { Statistics = ZabbixOutput.Extend, Top = Top is { } rules ? new() { Values = rules } : null },
        };
    }
}
