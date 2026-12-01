// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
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
    [ValidateRange(ValidateRangeKind.Positive)]
    public override ulong[]? Id { get; set; }

    /// <summary>The technical name for the copy.</summary>
    [Parameter(Mandatory = true, Position = 1)]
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

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        // Resolved before the prompt, so -WhatIf and -Confirm name the template ('template 'x' (id)'); a name that matches
        // nothing is its own ObjectNotFound record, written by the resolution, and nothing is copied.
        if (!TryTargets(out List<ZabbixReference<ZabbixTemplate>> references)) return;
        if (!TryRun(cancellationToken => ResolveTargetsAsync(references, cancellationToken), out IReadOnlyList<(ulong Id, string Target)>? resolved, references.ToArray())) return;
        foreach ((ulong id, string target) in resolved.DistinctBy(target => target.Id))
        {
            if (!ShouldProcess($"{target} -> '{NewName}'", "Copy template")) continue;
            if (TryRun(cancellationToken => CopyAsync(id, cancellationToken), out IReadOnlyList<ZabbixTemplate>? copies, target) && PassThru)
            {
                foreach (ZabbixTemplate copy in copies) WriteObject(copy);
            }
        }
    }

    private async Task<IReadOnlyList<ZabbixTemplate>> CopyAsync(ulong id, CancellationToken cancellationToken)
    {
        ZabbixTemplate source = (await ListAsync(ZabbixClient.Templates.GetAsync(new ZabbixTemplateGetParameters { TemplateIds = [id] }, cancellationToken), cancellationToken).ConfigureAwait(false)) is [{ } found, ..]
            ? found
            : throw new ItemNotFoundException($"template {id} does not exist on {Connected.Name}");
        string document = await ZabbixClient.Configuration.ExportAsync(
            new ZabbixConfigurationExportRequest { Format = "json", Options = new ZabbixConfigurationExportOptionRequest { Templates = [id] } },
            cancellationToken).ConfigureAwait(false);
        string renamed = ZabbixExportRename.Rename(document, "templates", "template", source.HostName!, NewName!);
        var rules = new ZabbixConfigurationImportRuleRequest
        {
            Templates = new ZabbixConfigurationImportRuleTemplateRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            Items = new ZabbixConfigurationImportRuleItemRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            Triggers = new ZabbixConfigurationImportRuleTriggerRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            Graphs = new ZabbixConfigurationImportRuleGraphRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            DiscoveryRules = new ZabbixConfigurationImportRuleDiscoveryRuleRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            ValueMaps = new ZabbixConfigurationImportRuleValueMapRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            HttpTests = new ZabbixConfigurationImportRuleHttpTestRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            TemplateLinkage = new ZabbixConfigurationImportRuleTemplateLinkageRequest { CreateMissing = true },
            TemplateDashboards = new ZabbixConfigurationImportRuleTemplateDashboardRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
        };
        await ZabbixClient.Configuration.ImportAsync(new ZabbixConfigurationImportRequest { Format = "json", Source = renamed, Rules = rules }, cancellationToken).ConfigureAwait(false);
        if (!PassThru) return [];
        var byName = new ZabbixTemplateGetParameters { Filter = new() { HostName = [NewName!] } };
        return await ListAsync(ZabbixClient.Templates.GetAsync(byName, cancellationToken), cancellationToken).ConfigureAwait(false);
    }
}
