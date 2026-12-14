// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Reconfigures a running active-proxy session's refresh cadence.</para>
/// <para type="description">
/// <c>-RefreshInterval</c> replaces the interval given
/// to <c>Start-ZbxActiveProxy -RefreshInterval</c> while the session keeps running, without losing the configuration
/// it holds: the next pull comes at the old interval, and the ones after it at the new. Pass <c>-PassThru</c> to write
/// the session.
/// </para>
/// </summary>
/// <remarks>
/// The session's proxy reads its <see cref="ZabbixProxyOptions.ConfigurationInterval"/> again after each pull, so the
/// interval is retuned live, without stopping the session or losing its held configuration.
/// </remarks>
[Cmdlet(VerbsCommon.Set, "ZbxActiveProxy", SupportsShouldProcess = true)]
[OutputType(typeof(ZabbixActiveProxySession))]
public sealed class SetZbxActiveProxyCommand : ZabbixCmdlet
{
    /// <summary>The session's name (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>), or the session: a piped one binds by its <c>Name</c>.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixSessionCompleter<ZabbixActiveProxySession>]
    public string Name { get; set; } = null!;

    /// <summary>How often to re-pull the configuration: Zabbix's time suffix (<c>'1m'</c>), seconds or a time span.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    [ZabbixDuration]
    public TimeSpan RefreshInterval { get; set; }

    /// <summary>Writes the session to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (!ZabbixContext.Sessions.TryGet(Name, out ZabbixActiveProxySession? session))
        {
            WriteError(new ErrorRecord(new ItemNotFoundException($"no active-proxy session is named '{Name}'"), "ZabbixActiveProxyNotFound", ErrorCategory.ObjectNotFound, Name));
            return;
        }
        if (!ShouldProcess(Name, $"Set active proxy refresh interval to {RefreshInterval}")) return;

        session.Retune(RefreshInterval);
        if (PassThru) WriteObject(session);
    }
}
