// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets where the module exports its logs, spans and metrics over OTLP.</para>
/// <para type="description">Shows the export setting for the connections and sessions opened from now on (Enabled,
/// Endpoint, Protocol, ServiceName, the names of the headers, and whether Enable-ZbxTelemetry or the environment decided
/// it), and how many connections and sessions export now. A connection's own is its ExportsTelemetry
/// property.</para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxTelemetry")]
[OutputType(typeof(ZabbixTelemetrySettings))]
public sealed class GetZbxTelemetryCommand : ZabbixCmdlet
{
    /// <inheritdoc/>
    private protected override void ProcessInput() => WriteResult(ZabbixModuleTelemetry.Current());
}
