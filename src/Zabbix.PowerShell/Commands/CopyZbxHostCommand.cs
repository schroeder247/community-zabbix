// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Copies a host to a new technical name on the same server.</para>
/// <para type="description">
/// Exports the host (<c>configuration.export</c>), sets its technical and visible name to <c>-NewName</c>, points
/// the document's references to the host (graph items, trigger expressions) at the copy, and imports the result
/// (<c>configuration.import</c>, creating what is missing): items, triggers, graphs, discovery rules, macros, tags and
/// interfaces come along. A calculated item's formula that names the host is not rewritten. With <c>-Force</c>, a
/// host already named <c>-NewName</c> (and its items, triggers, graphs and discovery rules) is updated from the copy;
/// without it, existing objects are left as they are. Writes nothing unless <c>-PassThru</c>. Supports
/// <c>-WhatIf</c>/<c>-Confirm</c> (ConfirmImpact Medium), naming the resolved host.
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
    [ValidateRange(ValidateRangeKind.Positive)]
    public override ulong[]? Id { get; set; }

    /// <summary>The technical name for the copy.</summary>
    [Parameter(Mandatory = true, Position = 1)]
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

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        // Resolved before the prompt, so -WhatIf and -Confirm name the host ('host 'x' (id)'); a name that matches
        // nothing is its own ObjectNotFound record, written by the resolution, and nothing is copied.
        if (!TryTargets(out List<ZabbixReference<ZabbixHost>> references)) return;
        if (!TryRun(cancellationToken => ResolveTargetsAsync(references, cancellationToken), out IReadOnlyList<(ulong Id, string Target)>? resolved, references.ToArray())) return;
        foreach ((ulong id, string target) in resolved.DistinctBy(target => target.Id))
        {
            if (!ShouldProcess($"{target} -> '{NewName}'", "Copy host")) continue;
            if (TryRun(cancellationToken => CopyAsync(id, cancellationToken), out IReadOnlyList<ZabbixHost>? copies, target) && PassThru)
            {
                foreach (ZabbixHost copy in copies) WriteObject(copy);
            }
        }
    }

    private async Task<IReadOnlyList<ZabbixHost>> CopyAsync(ulong id, CancellationToken cancellationToken)
    {
        ZabbixHost source = (await ZabbixClient.Hosts.GetAsync(new ZabbixHostGetParameters { HostIds = [id] }, cancellationToken).ConfigureAwait(false)) is [{ } found, ..]
            ? found
            : throw new ItemNotFoundException($"host {id} does not exist on {Connected.Name}");
        // The SDK's copy step by step, as ZabbixHostNode.CopyAsync makes it, so the command's reads stay its own: the source
        // by id (the node reads by name, one at most), and the copy only for -PassThru (the node always reads it back).
        ZabbixConfigurationDocument document = await ZabbixClient.Configuration.ExportDocumentAsync(
            new ZabbixConfigurationExportOptionRequest { Hosts = [id] }, cancellationToken).ConfigureAwait(false);
        var rules = new ZabbixConfigurationImportRuleRequest
        {
            Hosts = new ZabbixConfigurationImportRuleHostRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            Items = new ZabbixConfigurationImportRuleItemRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            Triggers = new ZabbixConfigurationImportRuleTriggerRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            Graphs = new ZabbixConfigurationImportRuleGraphRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            DiscoveryRules = new ZabbixConfigurationImportRuleDiscoveryRuleRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            ValueMaps = new ZabbixConfigurationImportRuleValueMapRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            HttpTests = new ZabbixConfigurationImportRuleHttpTestRequest { CreateMissing = true, UpdateExisting = Force.IsPresent },
            TemplateLinkage = new ZabbixConfigurationImportRuleTemplateLinkageRequest { CreateMissing = true },
        };
        await ZabbixClient.Configuration.ImportDocumentAsync(document.RenameHost(source.HostName!, NewName!), rules, cancellationToken).ConfigureAwait(false);
        if (!PassThru) return [];
        var byName = new ZabbixHostGetParameters { Filter = new() { HostName = [NewName!] } };
        return await ZabbixClient.Hosts.GetAsync(byName, cancellationToken).ConfigureAwait(false);
    }
}
