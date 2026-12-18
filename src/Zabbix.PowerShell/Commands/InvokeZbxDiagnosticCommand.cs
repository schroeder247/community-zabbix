// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Asks the server for diagnostic information about its own internal state (<c>task.create</c>, <c>ZBX_TM_DATA_TYPE_DIAGINFO</c>).</para>
/// <para type="description"><c>-Request</c> selects what to report: the typed <c>ZabbixTaskRequest</c>'s <c>HistoryCache</c>/<c>ValueCache</c>/<c>Preprocessing</c>/<c>Alerting</c>/<c>Lld</c> sections, cast from a hashtable. Creates a task on the server, so it supports <c>-WhatIf</c>/<c>-Confirm</c> (ConfirmImpact Low). Writes the created task, read back (<c>task.get</c>), whose <c>Result</c> carries the report once the server has run it: pipe it to <c>Get-ZbxTask</c> to read it again.</para>
/// </summary>
[Cmdlet(VerbsLifecycle.Invoke, "ZbxDiagnostic", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
[OutputType(typeof(ZabbixTaskRecord))]
public sealed class InvokeZbxDiagnosticCommand : ZabbixServerCmdlet
{
    // CTask::validateCreate makes task.create's request fields exclusive per type (diaginfo takes only the
    // section objects — an itemid or proxyids beside them is 'unexpected parameter'), and a section with no options
    // means its default stats, "extend".
    private static readonly ZabbixTaskRequest s_everySection = new()
    {
        HistoryCache = new() { Statistics = ZabbixOutput.Extend },
        ValueCache = new() { Statistics = ZabbixOutput.Extend },
        Preprocessing = new() { Statistics = ZabbixOutput.Extend },
        Alerting = new() { Statistics = ZabbixOutput.Extend },
        LowLevelDiscovery = new() { Statistics = ZabbixOutput.Extend },
    };

    /// <summary>What to report; every section when omitted.</summary>
    [Parameter(Position = 0, ValueFromPipeline = true)]
    public ZabbixTaskRequest? Request { get; set; }

    /// <summary>Creates the task without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        // task.create writes a task row the server acts on: a change, so -WhatIf previews it (ConfirmImpact Low: it
        // reports, it alters nothing the server monitors, so it never prompts by default).
        if (!ShouldProcessUnlessForced(Connected.Name, "Create diagnostic task", Force)) return;
        if (!TryRun(async cancellationToken =>
        {
            var request = new ZabbixTaskCreateRequest
            {
                Type = ZabbixTaskType.DiagnosticInformation,
                Request = Request ?? s_everySection,
            };
            ZabbixTaskId taskId = await ZabbixClient.Tasks.CreateAsync(request, cancellationToken).ConfigureAwait(false);
            // The created task, read back as New-ZbxTask reads it: task.create answers only its id.
            return await ZabbixClient.Tasks.GetAsync(new ZabbixTaskGetParameters { TaskIds = [taskId] }, cancellationToken).ConfigureAwait(false);
        }, out IReadOnlyList<ZabbixTaskRecord>? created, Connected.Name)) return;
        foreach (ZabbixTaskRecord task in created) WriteObject(task);
    }
}
