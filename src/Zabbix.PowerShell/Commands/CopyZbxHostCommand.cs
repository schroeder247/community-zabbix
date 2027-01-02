// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Copies a host to a new technical name on the same server.</para>
/// <para type="description">
/// Exports the host (<c>configuration.export</c>), sets its technical and visible name to <c>-NewName</c>, points
/// the document's references to the host (graph items, trigger expressions, calculated items' formulas) at the copy, and imports the result
/// (<c>configuration.import</c>, creating what is missing): items, triggers, graphs, discovery rules, macros, tags and
/// interfaces come along. With <c>-Force</c>, a
/// host already named <c>-NewName</c> (and its items, triggers, graphs and discovery rules) is updated from the copy;
/// without it, existing objects are left as they are. Writes nothing unless <c>-PassThru</c>. Supports
/// <c>-WhatIf</c>/<c>-Confirm</c> (ConfirmImpact Medium), naming the resolved host.
/// One run copies one host: a second host named or piped for the same
/// <c>-NewName</c> is an error (<c>ZabbixCopyNeedsOneSource</c>) and is not copied, since its import would merge into the first copy.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Copy, "ZbxHost", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(ZabbixHost))]
public sealed class CopyZbxHostCommand : ZabbixTargetCmdlet<ZabbixHost>
{
    /// <summary>The host to copy, by technical name: exact, as Zabbix stores it, with no wildcards; a name two hosts share is an error, and neither is copied. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixHost>]
    public override string[]? Name { get; set; }

    /// <summary>The host to copy, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ZabbixPositiveId]
    [ZabbixIdCompleter<ZabbixHost>]
    public ZabbixHostId[]? Id { get; set; }

    /// <inheritdoc/>
    private protected override ulong[]? IdValues
    {
        get => ZabbixIdValues.Numbers(Id);
        set => Id = ZabbixIdValues.Typed<ZabbixHostId>(value);
    }

    /// <summary>The technical name for the copy.</summary>
    [Parameter(Mandatory = true, Position = 1, ParameterSetName = ZabbixParameterSets.ByName)]
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ById)]
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.Pipeline)]
    [ValidateNotNullOrWhiteSpace]
    public string? NewName { get; set; }

    /// <summary>
    /// Updates a host that already has the new name (and its items, triggers, graphs and discovery rules) from the
    /// copy; without it, only what is missing is created.
    /// </summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <summary>Writes the copy, read back by its new name; without it the command writes nothing.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <inheritdoc/>
    private protected override string Doing => "copy";

    // The first source this run copies; every other is refused, since a second import under the same -NewName would
    // find the first copy and add what it lacks, merging two hosts into one.
    private (ulong Id, string Target)? _source;

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        // Resolved before the prompt, so -WhatIf and -Confirm name the host ('host 'x' (id)'); a name that matches
        // nothing is its own ObjectNotFound record, written by the resolution, and nothing is copied.
        if (!TryTargets(out List<ZabbixReference<ZabbixHost>> references)) return;
        if (!TryRun(cancellationToken => ResolveTargetsAsync(references, cancellationToken), out IReadOnlyList<(ulong Id, string Target)>? resolved, references.ToArray())) return;
        foreach ((ulong id, string target) in resolved.DistinctBy(target => target.Id))
        {
            if (_source is { } first)
            {
                if (first.Id != id)
                {
                    WriteError(new ErrorRecord(
                        new ArgumentException($"{target} is not copied: -NewName '{NewName}' names the copy of {first.Target}, and one -NewName can't name copies of two hosts."),
                        "ZabbixCopyNeedsOneSource", ErrorCategory.InvalidArgument, target));
                }
                continue;
            }
            _source = (id, target);
            if (!ShouldProcess($"{target} -> '{NewName}'", "Copy host")) continue;
            // The SDK's copy: the export, the rename, the import under its rules, and the copy read back by its new name.
            if (TryRun(cancellationToken => ZabbixClient.Hosts.ById(id).CopyAsync(NewName!, Force ? ZabbixHostResource.OverwriteCopyRules : ZabbixHostResource.CopyRules, cancellationToken), out ZabbixHost? copy, target) && PassThru)
                WriteResult(copy);
        }
    }
}
