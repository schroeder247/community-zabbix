// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Exports hosts, templates and other objects as a document (<c>configuration.export</c>).</para>
/// <para type="description">
/// Name what to export with <c>-HostGroup</c>, <c>-TemplateGroup</c>, <c>-HostReference</c>, <c>-Template</c>, <c>-Map</c>,
/// <c>-MediaType</c>, <c>-Dashboard</c>, <c>-Image</c> and <c>-RegularExpression</c>, or pipe the objects in (e.g. from
/// <c>Get-ZbxHost</c>): everything the pipeline brings is one export, written once when it ends. A host group exports
/// with the hosts in it, and a template group with the templates in it, so a group export can be imported as it stands.
/// Hosts and templates are exported <c>-BatchSize</c> at a time (a single large export exhausts the frontend's PHP
/// memory limit) and the answers merge into one document, written to the pipeline as text, or to <c>-Path</c>
/// (replacing the file unless <c>-NoClobber</c>; <c>-WhatIf</c> previews the write), in the format the file's extension
/// names unless <c>-Format</c> names it. The plaintext secrets in the export (passwords, SNMPv3 passphrases, client
/// secrets) are redacted by default, with a warning; pass <c>-Unredacted</c> to keep them. An export whose secrets cannot
/// be found is not written.
/// </para>
/// </summary>
/// <remarks>
/// The redaction is <see cref="ZabbixSecretDisclosure"/>'s. <c>configuration.export</c>'s own
/// <c>host_groups</c>/<c>template_groups</c> options export the group objects only
/// (<c>CConfigurationExport::gatherHostGroups</c>/<c>gatherTemplateGroups</c>, 7.0–8.0, read the group rows and
/// nothing else), so the command resolves the members itself (<c>host.get</c>/<c>template.get</c> by
/// <c>groupids</c>) into <c>hosts</c>/<c>templates</c>.
/// </remarks>
[Cmdlet(VerbsData.Export, "ZbxConfiguration", SupportsShouldProcess = true, DefaultParameterSetName = "Pipeline")]
[OutputType(typeof(string))]
public sealed class ExportZbxConfigurationCommand : ZabbixServerCmdlet
{
    /// <summary>
    /// The wire format: <c>json</c>, <c>xml</c> or <c>yaml</c>. When omitted, a file's extension names it (<c>.json</c>,
    /// <c>.xml</c>, <c>.yaml</c>/<c>.yml</c>), else <c>json</c>; given with a file whose extension names another format, it is
    /// refused (<c>ZabbixConfigurationFormatMismatch</c>).
    /// </summary>
    [Parameter]
    public ZabbixConfigurationFormat? Format { get; set; }

    /// <summary>Host groups to export, each with the hosts in it.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [Alias("GroupId")]
    [ZabbixReference<ZabbixHostGroup>]
    [ZabbixCompleter<ZabbixHostGroup>]
    public ZabbixReference<ZabbixHostGroup>[]? HostGroup { get; set; }

    /// <summary>Template groups to export, each with the templates in it.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixReference<ZabbixTemplateGroup>]
    [ZabbixCompleter<ZabbixTemplateGroup>]
    public ZabbixReference<ZabbixTemplateGroup>[]? TemplateGroup { get; set; }

    /// <summary>The hosts to export: names, ids, or the objects <c>Get-ZbxHost</c> writes.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [Alias("Host", "HostId")]
    [ZabbixReference<ZabbixHost>]
    [ZabbixCompleter<ZabbixHost>]
    public ZabbixReference<ZabbixHost>[]? HostReference { get; set; }

    /// <summary>The templates to export: names, ids, or the objects <c>Get-ZbxTemplate</c> writes.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [Alias("TemplateId")]
    [ZabbixReference<ZabbixTemplate>]
    [ZabbixCompleter<ZabbixTemplate>]
    public ZabbixReference<ZabbixTemplate>[]? Template { get; set; }

    /// <summary>The network maps to export: names, ids, or the objects <c>Get-ZbxMap</c> writes.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [Alias("MapId")]
    [ZabbixReference<ZabbixMap>]
    [ZabbixCompleter<ZabbixMap>]
    public ZabbixReference<ZabbixMap>[]? Map { get; set; }

    /// <summary>The media types to export: names, ids, or the objects <c>Get-ZbxMediaType</c> writes.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [Alias("MediaTypeId")]
    [ZabbixReference<ZabbixMediaType>]
    [ZabbixCompleter<ZabbixMediaType>]
    public ZabbixReference<ZabbixMediaType>[]? MediaType { get; set; }

    /// <summary>The dashboards to export: names, ids, or the objects <c>Get-ZbxDashboard</c> writes. Needs Zabbix 8.0 or later.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [Alias("DashboardId")]
    [ZabbixReference<ZabbixDashboard>]
    [ZabbixCompleter<ZabbixDashboard>]
    public ZabbixReference<ZabbixDashboard>[]? Dashboard { get; set; }

    /// <summary>The images to export: names, ids, or the objects <c>Get-ZbxImage</c> writes.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [Alias("ImageId")]
    [ZabbixReference<ZabbixImage>]
    [ZabbixCompleter<ZabbixImage>]
    public ZabbixReference<ZabbixImage>[]? Image { get; set; }

    /// <summary>The global regular expressions to export: names, ids, or the objects <c>Get-ZbxRegularExpression</c> writes. Needs Zabbix 8.0 or later.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [Alias("RegularExpressionId")]
    [ZabbixReference<ZabbixRegularExpression>]
    [ZabbixCompleter<ZabbixRegularExpression>]
    public ZabbixReference<ZabbixRegularExpression>[]? RegularExpression { get; set; }

    /// <summary>
    /// The piped object, which the parameters above read by property name: an object a <c>Get-</c> command wrote (a host
    /// is exported by its <c>HostId</c>, a template group by its <c>GroupId</c>), or a record whose columns name them.
    /// </summary>
    /// <remarks>
    /// Hidden, as <c>Get-</c>'s is: it keeps the piped object for <see cref="ZabbixPipedRecord.DropForeign"/>, so a piped
    /// record exports only its own object (an item's <c>HostId</c> is not a host to export), and a piped object that names
    /// nothing to export is refused as the binder refuses one.
    /// </remarks>
    [Parameter(ValueFromPipeline = true, DontShow = true)]
    public PSObject? InputObject { get; set; }

    /// <summary>
    /// Hosts and templates per <c>configuration.export</c> call (default 20); the documents merge into one. Lower it if
    /// the server's PHP memory limit is tight.
    /// </summary>
    [Parameter]
    [ValidateRange(1, 1000)]
    public int BatchSize { get; set; } = ExportZbxConfigurationCommand.DefaultBatchSize;

    /// <summary>
    /// Writes the export to this file instead of the pipeline; replaced unless <c>-NoClobber</c>. Wildcards that match
    /// one existing file name it; otherwise the path is the file's name as written.
    /// </summary>
    [Parameter(ParameterSetName = "Path", Mandatory = true)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    public string? Path { get; set; }

    /// <summary>Writes the export to this file instead of the pipeline, taken literally (no wildcards); replaced unless <c>-NoClobber</c>.</summary>
    [Parameter(ParameterSetName = "LiteralPath", Mandatory = true)]
    [Alias("PSPath", "LP")]
    [ValidateNotNullOrEmpty]
    public string? LiteralPath { get; set; }

    /// <summary>Leaves a file that already exists at <c>-Path</c> or <c>-LiteralPath</c> as it is (an error) rather than replacing it.</summary>
    [Parameter(ParameterSetName = "Path")]
    [Parameter(ParameterSetName = "LiteralPath")]
    public SwitchParameter NoClobber { get; set; }

    /// <summary>Includes the plaintext secrets (passwords, passphrases, client secrets) in the export rather than redacting them.</summary>
    /// <remarks>
    /// Not <c>-Force</c>, nor an alias of it: <c>-Force</c> skips the confirmation of the file's write, and as this it
    /// would write plaintext secrets to disk.
    /// </remarks>
    [Parameter]
    public SwitchParameter Unredacted { get; set; }

    /// <summary>Writes the file without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply. It never includes the secrets: that is <c>-Unredacted</c>.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    // The parameters written on the command line, which the pipeline never rebinds.
    private HashSet<string> _written = [];

    // Whether -TemplateGroup holds the template group the last record piped: the binder never set it, so it never
    // resets it either.
    private bool _templateGroupPiped;

    /// <inheritdoc/>
    protected override void BeginProcessing()
    {
        _written = [.. MyInvocation.BoundParameters.Keys];
        base.BeginProcessing();
    }

    // What the piped records named, per parameter, gathered for the one export EndProcessing makes; what the command line
    // wrote stays in the parameters, which the pipeline never rebinds.
    private readonly List<ZabbixReference<ZabbixHostGroup>> _hostGroups = [];
    private readonly List<ZabbixReference<ZabbixTemplateGroup>> _templateGroups = [];
    private readonly List<ZabbixReference<ZabbixHost>> _hosts = [];
    private readonly List<ZabbixReference<ZabbixTemplate>> _templates = [];
    private readonly List<ZabbixReference<ZabbixMap>> _maps = [];
    private readonly List<ZabbixReference<ZabbixMediaType>> _mediaTypes = [];
    private readonly List<ZabbixReference<ZabbixDashboard>> _dashboards = [];
    private readonly List<ZabbixReference<ZabbixImage>> _images = [];
    private readonly List<ZabbixReference<ZabbixRegularExpression>> _regularExpressions = [];

    // Whether a record was taken: a pipeline whose every object was refused, or that brought none, exports nothing.
    private bool _taken;

    /// <inheritdoc/>
    /// <remarks>
    /// Gathers what each piped object names; the export is one, in <see cref="FinishInput"/>, so the whole pipeline is
    /// one document (and one file), exported <c>-BatchSize</c> hosts and templates at a time and merged.
    /// </remarks>
    private protected override void ProcessInput()
    {
        try
        {
            if (!TryPiped()) return;
            _taken = true;
            Gather(nameof(HostGroup), HostGroup, _hostGroups);
            Gather(nameof(TemplateGroup), TemplateGroup, _templateGroups);
            Gather(nameof(HostReference), HostReference, _hosts);
            Gather(nameof(Template), Template, _templates);
            Gather(nameof(Map), Map, _maps);
            Gather(nameof(MediaType), MediaType, _mediaTypes);
            Gather(nameof(Dashboard), Dashboard, _dashboards);
            Gather(nameof(Image), Image, _images);
            Gather(nameof(RegularExpression), RegularExpression, _regularExpressions);
        }
        finally
        {
            // The next record's keys are its own (ZabbixPipedRecord.Forget): BoundAny and Gather read them.
            ZabbixPipedRecord.Forget(this, _written);
        }
    }

    // A parameter's value as this record bound it (the command line's is read once, at the end).
    private void Gather<TEntity>(string parameter, ZabbixReference<TEntity>[]? value, List<ZabbixReference<TEntity>> into)
    {
        if (value is not null && !_written.Contains(parameter) && MyInvocation.BoundParameters.ContainsKey(parameter)) into.AddRange(value);
    }

    /// <inheritdoc/>
    private protected override void FinishInput()
    {
        if (!_taken) return;
        Progress.Select((HostGroup?.Length ?? 0) + (TemplateGroup?.Length ?? 0) + (HostReference?.Length ?? 0)
            + (Template?.Length ?? 0) + (Map?.Length ?? 0) + (MediaType?.Length ?? 0)
            + (Dashboard?.Length ?? 0) + (Image?.Length ?? 0) + (RegularExpression?.Length ?? 0));
        string? file = null;
        ZabbixConfigurationFormat? format = Format;
        if ((Path ?? LiteralPath) is { } written)
        {
            if (ZabbixDocumentFile.ResolveOutput(this, written, literal: Path is null, out string resolved) is { } ambiguous)
            {
                WriteError(ambiguous);
                return;
            }
            if (ZabbixConfigurationFormatWire.Resolve(Format, resolved, out format) is { } mismatch)
            {
                WriteError(mismatch);
                return;
            }
            if (!ShouldProcessUnlessForced(resolved, "Write configuration export", Force)) return;
            file = resolved;
        }
        ZabbixConfigurationFormat exported = format ?? ZabbixConfigurationFormat.Json;
        _unresolved = false;
        Action<int, int> report = Progress.ObserveBatches();
        if (!TryRun(async cancellationToken =>
        {
            IReadOnlyList<ulong>? hostGroups = await IdsAsync(nameof(HostGroup), HostGroup, _hostGroups, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<ulong>? templateGroups = await IdsAsync(nameof(TemplateGroup), TemplateGroup, _templateGroups, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<ulong>? hosts = await IdsAsync(nameof(HostReference), HostReference, _hosts, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<ulong>? templates = await IdsAsync(nameof(Template), Template, _templates, cancellationToken).ConfigureAwait(false);
            var options = new ZabbixConfigurationExportOptionRequest
            {
                HostGroups = ZabbixIdValues.Ids<ZabbixHostGroupId>(hostGroups),
                TemplateGroups = ZabbixIdValues.Ids<ZabbixTemplateGroupId>(templateGroups),
                Hosts = ZabbixIdValues.Ids<ZabbixHostId>(Union(hosts, await HostsInAsync(ZabbixClient, hostGroups, cancellationToken).ConfigureAwait(false))),
                Templates = ZabbixIdValues.Ids<ZabbixTemplateId>(Union(templates, await TemplatesInAsync(ZabbixClient, templateGroups, cancellationToken).ConfigureAwait(false))),
                Maps = ZabbixIdValues.Ids<ZabbixMapId>(await IdsAsync(nameof(Map), Map, _maps, cancellationToken).ConfigureAwait(false)),
                MediaTypes = ZabbixIdValues.Ids<ZabbixMediaTypeId>(await IdsAsync(nameof(MediaType), MediaType, _mediaTypes, cancellationToken).ConfigureAwait(false)),
                Dashboards = ZabbixIdValues.Ids<ZabbixTemplateDashboardId>(await IdsAsync(nameof(Dashboard), Dashboard, _dashboards, cancellationToken).ConfigureAwait(false)),
                Images = ZabbixIdValues.Ids<ZabbixImageId>(await IdsAsync(nameof(Image), Image, _images, cancellationToken).ConfigureAwait(false)),
                GlobalRegularExpressions = ZabbixIdValues.Ids<ZabbixRegularExpressionId>(await IdsAsync(nameof(RegularExpression), RegularExpression, _regularExpressions, cancellationToken).ConfigureAwait(false)),
            };
            // Objects named and none of one kind found (each a not-found error already): an export of the rest would leave
            // out what was asked for, and one of nothing would replace -Path with an empty document.
            if (_unresolved) return null;
            return await ExportAsync(ZabbixClient, exported, options, BatchSize, cancellationToken, report).ConfigureAwait(false);
        }, out string? text, Connected.Name) || text is null)
        {
            return;
        }

        Emit(this, text, exported.ToWire(), file, Unredacted, NoClobber);
    }

    // The ids a parameter names: the command line's value and what every piped record named, each once; null (the option
    // left out) when neither gave any. After the last record a parameter the pipeline bound still holds that record's
    // value, so only a written one is read from the parameter itself.
    private async Task<IReadOnlyList<ulong>?> IdsAsync<TEntity>(string parameter, ZabbixReference<TEntity>[]? value, List<ZabbixReference<TEntity>> piped, CancellationToken cancellationToken)
    {
        ZabbixReference<TEntity>[]? written = _written.Contains(parameter) ? value : null;
        if (written is null && piped.Count == 0) return null;
        ZabbixReference<TEntity>[] named = [.. written ?? [], .. piped];
        IReadOnlyList<ulong> ids = [.. (await ResolveAsync(named, cancellationToken).ConfigureAwait(false)).Distinct()];
        if (ids.Count == 0 && named.Length > 0) _unresolved = true;
        return ids;
    }

    // Whether a kind of object was named and none of it found: the export is not written (Write's check).
    private bool _unresolved;

    // What a piped object names, kept by ZabbixPipedRecord's rule: a Zabbix record exports only its own object, and a
    // template group, whose GroupId is -HostGroup's alias as a host group's is, is put in -TemplateGroup. False, with the
    // binder's own refusal written, when the piped object names nothing to export.
    private bool TryPiped()
    {
        if (_templateGroupPiped)
        {
            TemplateGroup = null;
            MyInvocation.BoundParameters.Remove(nameof(TemplateGroup));
            _templateGroupPiped = false;
        }
        if (!MyInvocation.BoundParameters.ContainsKey(nameof(InputObject)) || _written.Contains(nameof(InputObject))) return true;
        object? piped = InputObject?.BaseObject;
        if (piped is not null && ZabbixPipedRecord.IsZabbixRecord(piped))
        {
            ZabbixPipedRecord.DropForeign(this, piped.GetType(), _written, nameof(InputObject));
            if (piped is ZabbixTemplateGroup { GroupId: not null } group && !_written.Contains(nameof(TemplateGroup)))
            {
                TemplateGroup = [ZabbixReference<ZabbixTemplateGroup>.Of(group)];
                MyInvocation.BoundParameters[nameof(TemplateGroup)] = TemplateGroup;
                _templateGroupPiped = true;
            }
        }
        if (piped is not null && ZabbixPipedRecord.BoundAny(this, _written, nameof(InputObject))) return true;
        string why = piped is null ? "it is $null, which names nothing to export" : ZabbixPipedRecord.WhyUnbound(piped);
        WriteError(new ErrorRecord(new ParameterBindingException("The input object cannot be bound to any parameter of the command: " + why + "."),
            ZabbixPipedRecord.EngineInputNotBound, ErrorCategory.InvalidArgument, InputObject));
        return false;
    }

    /// <summary>
    /// How many hosts and templates one <c>configuration.export</c> call carries by default: the number
    /// <see cref="ZabbixConfigurationClient.ExportDocumentAsync(ZabbixConfigurationExportOptionRequest, CancellationToken)"/>
    /// exports at a time, which the stock frontend's PHP memory limit exports.
    /// </summary>
    internal const int DefaultBatchSize = 20;

    /// <summary>
    /// Exports <paramref name="options"/>, its hosts and templates <paramref name="batchSize"/> at a time: the first
    /// call carries every other option too, and the answers merge into one document, a JSON one by the SDK's
    /// <see cref="ZabbixConfigurationDocument.Merge"/>, an XML or YAML one by the module's <see cref="ZabbixConfigurationText"/>.
    /// The batches are the SDK's own (<see cref="ZabbixConfigurationClient.ExportDocumentAsync(ZabbixConfigurationExportOptionRequest, int, CancellationToken)"/>),
    /// kept here for the formats the SDK doesn't read: each document is written as the server wrote it, so one call's
    /// answer is the text, whatever its format.
    /// </summary>
    internal static async Task<string> ExportAsync(ZabbixClient client, ZabbixConfigurationFormat format, ZabbixConfigurationExportOptionRequest options, int batchSize, CancellationToken cancellationToken, Action<int, int>? report = null)
    {
        IReadOnlyList<ulong> templates = [.. (options.Templates ?? []).Select(id => id.Value)];
        IReadOnlyList<ulong> hosts = [.. (options.Hosts ?? []).Select(id => id.Value)];
        if (templates.Count + hosts.Count <= batchSize)
        {
            bool several = templates.Count + hosts.Count > 1;
            if (several) report?.Invoke(0, 1);
            string document = await client.Configuration.ExportAsync(new ZabbixConfigurationExportRequest { Format = format, Options = options }, cancellationToken).ConfigureAwait(false);
            if (several) report?.Invoke(1, 1);
            return document;
        }

        int total = 1 + ((templates.Count + hosts.Count - 1) / batchSize);
        report?.Invoke(0, total);
        var documents = new List<string>();
        IEnumerable<(bool Template, ulong Id)> members = templates.Select(id => (true, id)).Concat(hosts.Select(id => (false, id)));
        foreach ((bool Template, ulong Id)[] batch in members.Chunk(batchSize))
        {
            ZabbixTemplateId[] batchTemplates = [.. batch.Where(member => member.Template).Select(member => member.Id)];
            ZabbixHostId[] batchHosts = [.. batch.Where(member => !member.Template).Select(member => member.Id)];
            ZabbixConfigurationExportOptionRequest part = documents.Count == 0
                ? options with { Templates = batchTemplates.Length == 0 ? null : batchTemplates, Hosts = batchHosts.Length == 0 ? null : batchHosts }
                : new ZabbixConfigurationExportOptionRequest { Templates = batchTemplates.Length == 0 ? null : batchTemplates, Hosts = batchHosts.Length == 0 ? null : batchHosts };
            documents.Add(await client.Configuration.ExportAsync(new ZabbixConfigurationExportRequest { Format = format, Options = part }, cancellationToken).ConfigureAwait(false));
            report?.Invoke(documents.Count, total);
        }
        return format == ZabbixConfigurationFormat.Json
            ? ZabbixConfigurationDocument.Merge(documents.Select(ZabbixConfigurationDocument.Parse)).ToString()
            : ZabbixConfigurationText.Merge(documents, format).ToText();
    }

    /// <summary>The ids of the hosts in <paramref name="groupIds"/> (<c>host.get groupids</c>); none asked for, no call.</summary>
    internal static async Task<IReadOnlyList<ulong>> HostsInAsync(ZabbixClient client, IReadOnlyList<ulong>? groupIds, CancellationToken cancellationToken)
    {
        if (groupIds is not { Count: > 0 }) return [];
        IReadOnlyList<ZabbixHost> hosts = await client.Hosts.ListAsync(
            new ZabbixHostGetParameters { GroupIds = [.. groupIds], Output = s_hostIdField }, cancellationToken).ConfigureAwait(false);
        return [.. hosts.Select(host => host.HostId!.Value.Value)];
    }

    /// <summary>The ids of the templates in <paramref name="groupIds"/> (<c>template.get groupids</c>); none asked for, no call.</summary>
    internal static async Task<IReadOnlyList<ulong>> TemplatesInAsync(ZabbixClient client, IReadOnlyList<ulong>? groupIds, CancellationToken cancellationToken)
    {
        if (groupIds is not { Count: > 0 }) return [];
        IReadOnlyList<ZabbixTemplate> templates = await client.Templates.ListAsync(
            new ZabbixTemplateGetParameters { GroupIds = [.. groupIds], Output = s_templateIdField }, cancellationToken).ConfigureAwait(false);
        return [.. templates.Select(template => template.TemplateId!.Value.Value)];
    }

    private static readonly ZabbixOutput<ZabbixHost> s_hostIdField = [ZabbixHostFields.HostId];
    private static readonly ZabbixOutput<ZabbixTemplate> s_templateIdField = [ZabbixTemplateFields.TemplateId];

    /// <summary>The named ids and the groups' members, each once; <see langword="null"/> (the option omitted) when both are empty.</summary>
    internal static IReadOnlyList<ulong>? Union(IReadOnlyList<ulong>? named, IReadOnlyList<ulong> members)
        => (named ?? []).Union(members).ToList() is { Count: > 0 } all ? all : named;

    /// <summary>
    /// Gates the secrets, then writes to the pipeline or a file (<see cref="ZabbixDocumentFile"/>: a failure is an error
    /// record). A document whose secrets cannot be found (<see cref="ZabbixDocumentSecrets.Redact"/>) is not written
    /// at all (<c>ZabbixConfigurationUnredactable</c>) unless <paramref name="includeSecrets"/> takes it as the server wrote it.
    /// </summary>
    internal static void Emit(ExportZbxConfigurationCommand cmdlet, string text, string format, string? path, bool includeSecrets, bool noClobber)
    {
        string output = text;
        if (!includeSecrets)
        {
            (string Text, int Count) redacted;
            try
            {
                redacted = ZabbixDocumentSecrets.Redact(text, format);
            }
            catch (InvalidDataException unredactable)
            {
                cmdlet.WriteError(new ErrorRecord(unredactable, "ZabbixConfigurationUnredactable", ErrorCategory.InvalidData, path));
                return;
            }
            if (!ZabbixSecretDisclosure.ShouldDisclose(cmdlet, redacted.Count, includeSecrets: false)) output = redacted.Text;
        }
        if (path is null) cmdlet.WriteResult(output);
        else if (ZabbixDocumentFile.Write(cmdlet, path, output, noClobber) is { } failed) cmdlet.WriteError(failed);
    }
}
