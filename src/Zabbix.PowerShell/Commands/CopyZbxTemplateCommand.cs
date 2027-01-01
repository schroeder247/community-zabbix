// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Copies a template to a new technical name on the same server.</para>
/// <para type="description">
/// Exports the template (<c>configuration.export</c>), sets its technical and visible name to <c>-NewName</c>, points
/// the document's references to the template (graph items, trigger expressions) at the copy, gives every part a new
/// UUID (the import matches a template and its parts by UUID first, so a copy that kept them would be the source), and
/// imports the result (<c>configuration.import</c>, creating what is missing). With <c>-Force</c>, a template
/// already named <c>-NewName</c> (and its items, triggers, graphs and discovery rules) is updated from the copy.
/// Writes nothing unless <c>-PassThru</c>. Supports <c>-WhatIf</c>/<c>-Confirm</c> (ConfirmImpact Medium), naming the
/// resolved template.
/// One run copies one template: a second template named or piped for the same
/// <c>-NewName</c> is an error (<c>ZabbixCopyNeedsOneSource</c>) and is not copied, since its import would merge into the first copy.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Copy, "ZbxTemplate", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(ZabbixTemplate))]
public sealed class CopyZbxTemplateCommand : ZabbixTargetCmdlet<ZabbixTemplate>
{
    /// <summary>The template to copy, by technical name: exact, as Zabbix stores it, with no wildcards; a name two templates share is an error, and neither is copied. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixTemplate>]
    public override string[]? Name { get; set; }

    /// <summary>The template to copy, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ZabbixPositiveId]
    [ZabbixIdCompleter<ZabbixTemplate>]
    public ZabbixTemplateId[]? Id { get; set; }

    /// <inheritdoc/>
    private protected override ulong[]? IdValues
    {
        get => ZabbixIdValues.Numbers(Id);
        set => Id = ZabbixIdValues.Typed<ZabbixTemplateId>(value);
    }

    /// <summary>The technical name for the copy.</summary>
    [Parameter(Mandatory = true, Position = 1, ParameterSetName = ZabbixParameterSets.ByName)]
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ById)]
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.Pipeline)]
    [ValidateNotNullOrWhiteSpace]
    public string? NewName { get; set; }

    /// <summary>
    /// Updates a template that already has the new name (and its items, triggers, graphs and discovery rules) from the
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
    // find the first copy and add what it lacks, merging two templates into one.
    private (ulong Id, string Target)? _source;

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        // Resolved before the prompt, so -WhatIf and -Confirm name the template ('template 'x' (id)'); a name that matches
        // nothing is its own ObjectNotFound record, written by the resolution, and nothing is copied.
        if (!TryTargets(out List<ZabbixReference<ZabbixTemplate>> references)) return;
        if (!TryRun(cancellationToken => ResolveTargetsAsync(references, cancellationToken), out IReadOnlyList<(ulong Id, string Target)>? resolved, references.ToArray())) return;
        foreach ((ulong id, string target) in resolved.DistinctBy(target => target.Id))
        {
            if (_source is { } first)
            {
                if (first.Id != id)
                {
                    WriteError(new ErrorRecord(
                        new ArgumentException($"{target} is not copied: -NewName '{NewName}' names the copy of {first.Target}, and one -NewName can't name copies of two templates."),
                        "ZabbixCopyNeedsOneSource", ErrorCategory.InvalidArgument, target));
                }
                continue;
            }
            _source = (id, target);
            if (!ShouldProcess($"{target} -> '{NewName}'", "Copy template")) continue;
            // The SDK's copy: the export, the rename, the import under its rules, and the copy read back by its new name.
            if (TryRun(cancellationToken => ZabbixClient.Templates.CopyAsync(id, NewName!, Force ? ZabbixTemplateClient.OverwriteCopyRules : ZabbixTemplateClient.CopyRules, cancellationToken), out ZabbixTemplate? copy, target) && PassThru)
                WriteResult(copy);
        }
    }
}
