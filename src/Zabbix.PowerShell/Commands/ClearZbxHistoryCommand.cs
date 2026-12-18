// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Deletes items' history and trends (<c>history.clear</c>) — the heaviest delete the server runs.</para>
/// </summary>
[Cmdlet(VerbsCommon.Clear, "ZbxHistory", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
public sealed class ClearZbxHistoryCommand : ZabbixBatchedTargetCmdlet<ZabbixItem>
{
    /// <summary>The items whose history to clear, by name: exact, as Zabbix stores it, with no wildcards; a name two items share (on two hosts) is an error, and neither is cleared. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixItem>]
    public override string[]? Name { get; set; }

    /// <summary>The items whose history to clear, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ZabbixPositiveId]
    public ZabbixItemId[]? Id { get; set; }

    /// <inheritdoc/>
    private protected override ulong[]? IdValues
    {
        get => ZabbixIdValues.Numbers(Id);
        set => Id = ZabbixIdValues.Typed<ZabbixItemId>(value);
    }

    /// <summary>Clears without asking (both questions); <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    private bool _yesToAll;
    private bool _noToAll;

    /// <inheritdoc/>
    private protected override string Doing => "clear the history of";

    /// <inheritdoc/>
    protected override void ProcessRecord() => Gather(Clear);

    /// <inheritdoc/>
    protected override void EndProcessing() => Release(Clear);

    private void Clear(IReadOnlyList<ZabbixReference<ZabbixItem>> arrived)
    {
        // Resolved first, then confirmed per item by name: ShouldProcess (ConfirmImpact High) and, as the heaviest
        // delete the server runs, the second ShouldContinue question (Yes to All answers the rest), unless -Force.
        if (!TryRun(cancellationToken => ResolveTargetsAsync(arrived, cancellationToken), out IReadOnlyList<(ulong Id, string Target)>? targets, arrived.ToArray())) return;
        List<ulong> ids = [];
        foreach ((ulong id, string target) in targets.DistinctBy(target => target.Id))
            if (ShouldChange(target, "Clear history", Force, ref _yesToAll, ref _noToAll)) ids.Add(id);
        ChangeInBatches(ids, Batch, ThrottleLimit, Policy, (ids, options, cancellationToken) => ZabbixBatchIds.OfAsync<ZabbixItemId>(ZabbixClient.History.ClearAsync([.. ids], options, cancellationToken), id => id.Value));
    }
}
