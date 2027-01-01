// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Stops exporting the module's telemetry for the connections and sessions opened from now on.</para>
/// <para type="description">The connections and sessions that export go on exporting until they close
/// (Disconnect-ZbxServer, the Stop- command of a session), and the last one out flushes and unloads the exporters. It
/// turns off an export that Enable-ZbxTelemetry, or OTEL_EXPORTER_OTLP_ENDPOINT at load, turned on.</para>
/// </summary>
/// <remarks>
/// <c>Disable</c>, as every <c>Disable-</c> command here: it supports <c>-WhatIf</c> and <c>-Force</c>, at low impact.
/// </remarks>
[Cmdlet(VerbsLifecycle.Disable, "ZbxTelemetry", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
[OutputType(typeof(ZabbixTelemetrySettings))]
public sealed class DisableZbxTelemetryCommand : ZabbixCmdlet
{
    /// <summary>Writes the settings, as Get-ZbxTelemetry does, to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>Stops export without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (!ShouldProcessUnlessForced("OTLP export", "Stop exporting the module's telemetry", Force)) return;
        ZabbixModuleTelemetry.Disable();
        if (PassThru) WriteResult(ZabbixModuleTelemetry.Current());
    }
}
