// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Previews what <c>Import-ZbxConfiguration</c> would change, without applying it (<c>configuration.importcompare</c>).</para>
/// <para type="description">The diff's "before" side carries the live server's current credentials for updated
/// objects, so a diff with plaintext secrets is gated the same way <c>Export-ZbxConfiguration</c> is.</para>
/// </summary>
[Cmdlet(VerbsData.Compare, "ZbxConfiguration", DefaultParameterSetName = ParameterSets.Path)]
[OutputType(typeof(ZabbixConfigurationComparison))]
public sealed class CompareZbxConfigurationCommand : ZabbixServerCmdlet
{
    private static class ParameterSets
    {
        public const string Text = "Text";
        public const string Path = "Path";
        public const string LiteralPath = "LiteralPath";
    }

    /// <summary>The document text to compare against the live server.</summary>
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

    /// <summary>The same typed rules <c>Import-ZbxConfiguration -Rules</c> takes, with the same default: <see cref="ZabbixConfigurationImportRuleRequest.CreateAndUpdate"/>.</summary>
    [Parameter]
    [ValidateNotNull]
    public ZabbixConfigurationImportRuleRequest Rules { get; set; } = ZabbixConfigurationImportRuleRequest.CreateAndUpdate;

    /// <summary>Includes plaintext credentials the diff's "before" side carries, rather than redacting them.</summary>
    [Parameter]
    public SwitchParameter Unredacted { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (ParameterSetName == ParameterSets.Text)
        {
            Compare(Source!, "<pipeline document>", Format);
            return;
        }
        foreach ((string file, string text, ErrorRecord? unreadable) in Visit(ZabbixDocumentFile.ReadAll(this, Path ?? LiteralPath!, literal: Path is null)))
        {
            if (unreadable is not null) WriteError(unreadable);
            else if (ZabbixConfigurationFormatWire.Resolve(Format, file, out ZabbixConfigurationFormat? format) is { } mismatch) WriteError(mismatch);
            else Compare(text, file, format);
        }
    }

    // One document's difference from the live server.
    private void Compare(string text, string target, ZabbixConfigurationFormat? format)
    {
        if (!TryRun(cancellationToken => ZabbixClient.Configuration.ImportCompareAsync(
            new ZabbixConfigurationImportRequest { Format = format ?? ZabbixConfigurationFormatWire.Detect(text), Source = text, Rules = Rules }, cancellationToken), out ZabbixConfigurationComparison? diff, target))
        {
            return;
        }

        // The secrets are found in the diff's JSON, as they are in an exported document; the comparison is read back from
        // the redacted text, so the written object never holds one the user didn't ask for.
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<ZabbixConfigurationComparison> contract = ZabbixContracts.Of<ZabbixConfigurationComparison>();
        string raw = JsonSerializer.Serialize(diff, contract);
        if (raw == "{}") return;                                         // in sync: nothing to write, as the server's [] is
        (string redacted, int count) = ZabbixDocumentSecrets.Redact(raw, "json");
        ZabbixConfigurationComparison shown = ZabbixSecretDisclosure.ShouldDisclose(this, count, Unredacted)
            ? diff!
            : JsonSerializer.Deserialize(redacted, contract)!;
        WriteResult(shown);
    }
}
