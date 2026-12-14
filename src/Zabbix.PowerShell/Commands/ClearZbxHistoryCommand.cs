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
public sealed class ClearZbxHistoryCommand : ZabbixTargetCmdlet<ZabbixItem>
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
    [ValidateRange(ValidateRangeKind.Positive)]
    public override ulong[]? Id { get; set; }

    /// <summary>Clears without asking (both questions); <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    private readonly List<ZabbixReference<ZabbixItem>> _items = [];
    private bool _yesToAll;
    private bool _noToAll;

    /// <inheritdoc/>
    private protected override string Doing => "clear the history of";

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (TryTargets(out List<ZabbixReference<ZabbixItem>> references)) _items.AddRange(references);
    }

    /// <inheritdoc/>
    protected override void EndProcessing()
    {
        // Resolved first, then confirmed per item by name: ShouldProcess (ConfirmImpact High) and, as the heaviest
        // delete the server runs, the second ShouldContinue question (Yes to All answers the rest), unless -Force.
        if (_items.Count == 0) return;
        if (!TryRun(cancellationToken => ResolveTargetsAsync(_items, cancellationToken), out IReadOnlyList<(ulong Id, string Target)>? targets, _items.ToArray())) return;
        List<ulong> ids = [];
        foreach ((ulong id, string target) in targets.DistinctBy(target => target.Id))
            if (ShouldChange(target, "Clear history", Force, ref _yesToAll, ref _noToAll)) ids.Add(id);
        if (ids.Count == 0) return;
        TryRun(cancellationToken => ZabbixClient.History.ClearAsync(ids, cancellationToken), out _, ids);
    }
}
