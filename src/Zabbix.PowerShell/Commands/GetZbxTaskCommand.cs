// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets server-side tasks (<c>task.get</c>): the status of a diagnostic or a configuration reload previously requested.</para>
/// <para type="description">
/// By id (a piped id, or a piped object with a <c>TaskId</c>, e.g. from <c>Invoke-ZbxCheckNow</c>, <c>Invoke-ZbxDiagnostic</c> or
/// <c>Sync-ZbxProxyConfig</c>), or every task the server still tracks. There is no name, <c>-Filter</c> or search
/// selection. The server answers only diagnostic and configuration reload tasks, and only to a super admin: a check-now
/// task's id selects nothing. <c>-First</c> and <c>-Skip</c> page the answer.
/// </para>
/// </summary>
/// <remarks>
/// Hand-written: <c>ZabbixTaskGetParameters</c> has neither <c>filter</c> nor <c>search</c> (only <c>taskids</c>), so
/// it cannot implement <see cref="IZabbixGetParameters"/>. <c>task.get</c> selects <c>t.type=ZBX_TM_TASK_DATA</c>
/// (<c>CTask.php</c>, 7.0 to 8.0), the type <c>task.create</c> gives the diagnostic and reload tasks, never a check-now.
/// </remarks>
[Cmdlet(VerbsCommon.Get, "ZbxTask", SupportsPaging = true)]
[OutputType(typeof(ZabbixTaskRecord))]
public sealed class GetZbxTaskCommand : ZabbixServerCmdlet
{
    /// <summary>The task ids, given here or piped (an id, or an object with a <c>TaskId</c>); every task the server still tracks when omitted.</summary>
    [Parameter(Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [Alias("TaskId")]
    [ZabbixId]
    public ZabbixTaskId[]? Id { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        // Every task only when none is named: a piped object that names none (a $null, an id of 0, Zabbix's none) is
        // refused as the binder refuses an object it cannot bind, and an -Id of zeros reads nothing.
        ZabbixTaskId[]? ids = Id is null ? null : [.. Id.Where(id => id.Value != 0)];
        if (ids is { Length: 0 } || (ids is null && MyInvocation.ExpectingInput))
        {
            if (MyInvocation.ExpectingInput)
            {
                WriteError(new ErrorRecord(new ParameterBindingException("The input object cannot be bound to any parameter of the command: it names no task."),
                    ZabbixPipedRecord.EngineInputNotBound, ErrorCategory.InvalidArgument, Id));
            }
            return;
        }
        if (Paging.Exhausted) return;
        var parameters = new ZabbixTaskGetParameters { TaskIds = ids };
        if (TryRun(cancellationToken => ZabbixClient.Tasks.ListAsync(parameters, cancellationToken), out IReadOnlyList<ZabbixTaskRecord>? tasks, parameters)) WritePaged(tasks);
    }
}
