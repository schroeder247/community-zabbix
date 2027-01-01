// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Applies a configuration document to the server (<c>configuration.import</c>).</para>
/// </summary>
[Cmdlet(VerbsData.Import, "ZbxConfiguration", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium, DefaultParameterSetName = ParameterSets.Path)]
public sealed class ImportZbxConfigurationCommand : ZabbixServerCmdlet
{
    private static class ParameterSets
    {
        public const string Text = "Text";
        public const string Path = "Path";
        public const string LiteralPath = "LiteralPath";
    }

    /// <summary>The configuration document as text (JSON, XML or YAML), such as <c>Get-Content -Raw</c> reads or <c>Export-ZbxConfiguration</c> writes.</summary>
    [Parameter(ParameterSetName = ParameterSets.Text, Mandatory = true, ValueFromPipeline = true)]
    [ValidateNotNullOrEmpty]
    public string? Source { get; set; }

    /// <summary>
    /// Paths of document files; PowerShell wildcards (<c>*.json</c>) are expanded, and each file is its own document.
    /// </summary>
    [Parameter(ParameterSetName = ParameterSets.Path, Mandatory = true, Position = 0)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    public string[]? Path { get; set; }

    /// <summary>Paths of document files, taken literally (no wildcards); a piped file (<c>Get-ChildItem *.json</c>) binds by its <c>PSPath</c>.</summary>
    [Parameter(ParameterSetName = ParameterSets.LiteralPath, Mandatory = true, ValueFromPipelineByPropertyName = true)]
    [Alias("PSPath", "LP")]
    [ValidateNotNullOrEmpty]
    public string[]? LiteralPath { get; set; }

    /// <summary>
    /// The document's wire format: <c>json</c>, <c>xml</c> or <c>yaml</c>. When omitted, a file's extension names it
    /// (<c>.json</c>, <c>.xml</c>, <c>.yaml</c>/<c>.yml</c>), else the text's first character does (<c>{</c> JSON,
    /// <c>&lt;</c> XML, otherwise YAML); a file whose extension names another format than <c>-Format</c> is refused
    /// (<c>ZabbixConfigurationFormatMismatch</c>) and the other files go on.
    /// </summary>
    [Parameter]
    public ZabbixConfigurationFormat? Format { get; set; }

    /// <summary>
    /// What each object family does when the document names an object that exists, or does not (the typed <c>rules</c> of
    /// <c>configuration.import</c>). Default: <see cref="ZabbixConfigurationImportRuleRequest.CreateAndUpdate"/>, which
    /// creates what is missing, updates what exists and deletes nothing, as the SDK's <c>ImportDocumentAsync</c> does
    /// without rules.
    /// </summary>
    [Parameter]
    [ValidateNotNull]
    public ZabbixConfigurationImportRuleRequest Rules { get; set; } = ZabbixConfigurationImportRuleRequest.CreateAndUpdate;

    /// <summary>Skips the confirmations, the second one a rule that deletes asks for included; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <summary>
    /// Imports a document whose secrets were redacted (<c>***REDACTED***</c>, as <c>Export-ZbxConfiguration</c> writes them
    /// without <c>-Unredacted</c>): each object it creates, or updates under -Rules, then has that text as its password,
    /// passphrase or SNMP community until it is set again. Without it such a document is refused
    /// (<c>ZabbixConfigurationRedacted</c>) and the other documents go on.
    /// </summary>
    [Parameter]
    public SwitchParameter AllowRedacted { get; set; }

    /// <inheritdoc/>
    /// <remarks>
    /// A sink, as a changing cmdlet is (Learn, "Support the PassThru Parameter"): <c>configuration.import</c> answers
    /// nothing a script reads unless it asks for the missing objects, which the cmdlet doesn't. One
    /// confirmation per document (<c>ConfirmImpact.Medium</c>: it asks when <c>$ConfirmPreference</c> is Medium or lower,
    /// or with <c>-Confirm</c>), and a second question (<c>ShouldContinue</c>) at any <c>$ConfirmPreference</c> when a
    /// rule deletes what the document does not name (<c>deleteMissing</c>), so an import that can delete asks before it
    /// does unless <c>-Force</c> or <c>-Confirm:$false</c> answers for it.
    /// </remarks>
    private protected override void ProcessInput()
    {
        if (ParameterSetName == ParameterSets.Text)
        {
            Import(Source!, "<pipeline document>", Format);
            return;
        }
        foreach ((string file, string text, ErrorRecord? unreadable) in Visit(ZabbixDocumentFile.ReadAll(this, Path ?? LiteralPath!, literal: Path is null)))
        {
            if (unreadable is not null) WriteError(unreadable);
            else if (ZabbixConfigurationFormatWire.Resolve(Format, file, out ZabbixConfigurationFormat? format) is { } mismatch) WriteError(mismatch);
            else Import(text, file, format);
        }
    }

    /// <summary>
    /// Whether a rule deletes what the document does not name: the <c>deleteMissing</c> of every rule family that has one,
    /// read from the typed records (never from the text a serializer writes).
    /// </summary>
    /// <param name="rules">The import's rules.</param>
    internal static bool DeletesMissing(ZabbixConfigurationImportRuleRequest rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.DiscoveryRules?.DeleteMissing is true || rules.Graphs?.DeleteMissing is true || rules.HttpTests?.DeleteMissing is true
            || rules.Items?.DeleteMissing is true || rules.TemplateDashboards?.DeleteMissing is true || rules.TemplateLinkage?.DeleteMissing is true
            || rules.Triggers?.DeleteMissing is true || rules.ValueMaps?.DeleteMissing is true;
    }

    // One document: checked for redacted secrets, confirmed, then imported.
    private void Import(string text, string target, ZabbixConfigurationFormat? format)
    {
        ZabbixConfigurationFormat wire = format ?? ZabbixConfigurationFormatWire.Detect(text);
        if (!AllowRedacted && ZabbixDocumentSecrets.Redacted(text, wire.ToWire()) is > 0 and int redacted)
        {
            WriteError(new ErrorRecord(
                new PSArgumentException($"'{target}' holds {redacted} secret(s) redacted to '***REDACTED***', as Export-ZbxConfiguration writes them without -Unredacted: importing it would write that text over each real password, passphrase or SNMP community. Import an export made with -Unredacted, or pass -AllowRedacted to import the placeholders as they are."),
                "ZabbixConfigurationRedacted", ErrorCategory.InvalidData, target));
            return;
        }
        if (DeletesMissing(Rules)
            ? !ShouldChange(target, "Import configuration, deleting what the document does not name", Force)
            : !ShouldProcessUnlessForced(target, "Import configuration", Force))
        {
            return;
        }

        TryRun(cancellationToken => ZabbixClient.Configuration.ImportAsync(
            new ZabbixConfigurationImportRequest { Format = wire, Source = text, Rules = Rules }, cancellationToken), out ZabbixConfigurationImportResult? _, target);
    }
}
