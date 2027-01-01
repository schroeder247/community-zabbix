// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Asks the server to poll items now, rather than at their next scheduled check (<c>task.create</c>, <c>ZBX_TM_TASK_CHECK_NOW</c>).</para>
/// <para type="description">Writes the created tasks' typed ids (ZabbixTaskId). The server keeps no record of a check-now task that <c>task.get</c>
/// answers (it answers only diagnostic and reload tasks), so the ids are what there is to write.</para>
/// </summary>
[Cmdlet(VerbsLifecycle.Invoke, "ZbxCheckNow", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true)]
[OutputType(typeof(ZabbixTaskId))]
public sealed class InvokeZbxCheckNowCommand : ZabbixBatchedTargetCmdlet<ZabbixItem>
{
    /// <summary>The items to poll now, by name: exact, as Zabbix stores it, with no wildcards; a name two items share (on two hosts) is an error, and neither is polled. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixItem>]
    public override string[]? Name { get; set; }

    /// <summary>The items to poll now, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ZabbixPositiveId]
    [ZabbixIdCompleter<ZabbixItem>]
    public ZabbixItemId[]? Id { get; set; }

    /// <inheritdoc/>
    private protected override ulong[]? IdValues
    {
        get => ZabbixIdValues.Numbers(Id);
        set => Id = ZabbixIdValues.Typed<ZabbixItemId>(value);
    }

    /// <summary>Asks for the checks without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override string Doing => "check now";

    /// <inheritdoc/>
    private protected override void ProcessInput() => Gather(Check);

    /// <inheritdoc/>
    private protected override void FinishInput() => Release(Check);

    private void Check(IReadOnlyList<ZabbixReference<ZabbixItem>> arrived)
    {
        // The created task ids (task.create's taskids), of every batch the server answered.
        List<ZabbixTaskId> taskIds = [];
        ConfirmAndChange(arrived, "Check item now", Force, (ids, options, cancellationToken) => ZabbixBatchIds.OfAsync<ZabbixTaskCreateRequest>(
            CreateAsync([.. ids.Select(id => new ZabbixTaskCreateRequest { Type = ZabbixTaskType.CheckNow, Request = new ZabbixTaskRequest { ItemId = id } })], options, taskIds, cancellationToken),
            request => request.Request!.ItemId!.Value.Value));
        foreach (ZabbixTaskId task in taskIds) WriteResult(task);
    }

    // task.create in batches, keeping the task ids the answered batches created, also when one batch failed.
    private async Task CreateAsync(IReadOnlyList<ZabbixTaskCreateRequest> requests, ZabbixBatchOptions options, List<ZabbixTaskId> taskIds, CancellationToken cancellationToken)
    {
        try
        {
            taskIds.AddRange(await ZabbixClient.Tasks.CreateAsync(requests, options, cancellationToken).ConfigureAwait(false));
        }
        catch (ZabbixBatchException<ZabbixTaskCreateRequest> failure)
        {
            taskIds.AddRange(failure.Answered.Select(ZabbixTaskId.FromUInt64));
            throw;
        }
    }
}
