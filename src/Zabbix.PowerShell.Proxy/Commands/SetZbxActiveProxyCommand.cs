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
    /// <summary>
    /// The sessions' names (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>), with wildcards, or the sessions themselves, given
    /// or piped. A name without wildcards that no session has is an <c>ObjectNotFound</c> error.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    [ZabbixSessionCompleter<ZabbixActiveProxySession>]
    public string[] Name { get; set; } = null!;

    /// <summary>How often to re-pull the configuration: Zabbix's time suffix (<c>'1m'</c>), seconds or a time span; greater than zero.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    [ZabbixDuration]
    public TimeSpan RefreshInterval { get; set; }

    /// <summary>Writes the session to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        IReadOnlyList<ZabbixActiveProxySession> selected = ZabbixSessionNames.Select(ZabbixContext.Sessions.OfType<ZabbixActiveProxySession>(), Name, out IReadOnlyList<string> missing);
        foreach (string name in missing)
            WriteError(new ErrorRecord(new ItemNotFoundException($"no active-proxy session is named '{name}'"), "ZabbixActiveProxyNotFound", ErrorCategory.ObjectNotFound, name));
        foreach (ZabbixActiveProxySession session in Visit(selected))
        {
            if (!ShouldProcess(session.Name, $"Set active proxy refresh interval to {RefreshInterval}")) continue;
            session.Retune(RefreshInterval);
            if (PassThru) WriteResult(session);
        }
    }
}
