// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds the result of a task the server gave a proxy, for a page of proxy data.</para>
/// <para type="description">
/// Writes a <c>ZabbixProxyTaskResult</c> for <c>-Task</c>, a task from a <c>proxy data</c> answer
/// (<c>(Send-ZbxProxyData ...).Tasks</c>): completed with <c>-Info</c> as the command's output, or failed, with
/// <c>-Failed</c>, with <c>-Info</c> as the reason. It goes back to the server in <c>New-ZbxProxyData -TaskResult</c>. A
/// session's task handler (<c>Register-ZbxProxyTaskHandler</c>) builds its results itself; this is for a proxy
/// driven by hand with <c>Send-ZbxProxyData</c>.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.New, "ZbxProxyTaskResult")]
[OutputType(typeof(ZabbixProxyTaskResult))]
public sealed class NewZbxProxyTaskResultCommand : ZabbixCmdlet
{
    /// <summary>The task the result answers.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [ValidateNotNull]
    public ZabbixProxyTask Task { get; set; } = null!;

    /// <summary>The command's output, or with <c>-Failed</c> the reason it failed.</summary>
    [Parameter(Position = 1)]
    [AllowEmptyString]
    public string? Info { get; set; }

    /// <summary>The task failed or could not run: <c>-Info</c> is the reason, which <c>-Failed</c> requires.</summary>
    [Parameter]
    public SwitchParameter Failed { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (Failed && string.IsNullOrEmpty(Info))
        {
            ThrowTerminatingError(new ErrorRecord(new ArgumentException("-Failed needs -Info, the reason the task failed."), "ZabbixProxyTaskResultInfoMissing", ErrorCategory.InvalidArgument, Task));
        }
        WriteResult(Failed ? ZabbixProxyTaskResult.Failed(Task, Info!) : ZabbixProxyTaskResult.Completed(Task, Info));
    }
}
