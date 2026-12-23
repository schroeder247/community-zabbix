// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public partial class ZabbixTemplateClient
{
    /// <summary>Sets the client a copy exports and imports through.</summary>
    internal ZabbixClient? Owner { get; set; }

    /// <summary>
    /// Gets the rules a copy imports under when the caller names none: what is missing of the template and of what it holds
    /// is created, and nothing that exists is changed.
    /// </summary>
    public static ZabbixConfigurationImportRuleRequest CopyRules { get; } = Rules(updateExisting: false);

    /// <summary>
    /// Gets the rules that also update what exists: a template already named as the copy, and its items, triggers, graphs,
    /// discovery rules, value maps, web scenarios and dashboards, take the copy's values.
    /// </summary>
    public static ZabbixConfigurationImportRuleRequest OverwriteCopyRules { get; } = Rules(updateExisting: true);

    private static ZabbixConfigurationImportRuleRequest Rules(bool updateExisting) => new()
    {
        Templates = new() { CreateMissing = true, UpdateExisting = updateExisting },
        Items = new() { CreateMissing = true, UpdateExisting = updateExisting },
        Triggers = new() { CreateMissing = true, UpdateExisting = updateExisting },
        Graphs = new() { CreateMissing = true, UpdateExisting = updateExisting },
        DiscoveryRules = new() { CreateMissing = true, UpdateExisting = updateExisting },
        ValueMaps = new() { CreateMissing = true, UpdateExisting = updateExisting },
        HttpTests = new() { CreateMissing = true, UpdateExisting = updateExisting },
        TemplateDashboards = new() { CreateMissing = true, UpdateExisting = updateExisting },
        TemplateLinkage = new() { CreateMissing = true },
    };

    /// <summary>
    /// Copies a template to a new technical name on the same server: exports it (<c>configuration.export</c>) in JSON, renames
    /// it, its references and its UUIDs in the document (<see cref="ZabbixConfigurationDocument.RenameTemplate"/>), imports
    /// the result (<c>configuration.import</c>) under <see cref="CopyRules"/>, and reads the copy back. A template already
    /// named <paramref name="newName"/> is left as it is, and only what it lacks is created.
    /// </summary>
    /// <param name="templateId">The id of the template to copy.</param>
    /// <param name="newName">The copy's technical and visible name.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The copy, as <c>template.get</c> reads it by its new name.</returns>
    /// <exception cref="ArgumentException"><paramref name="newName"/> is <see langword="null"/>, empty or white space.</exception>
    /// <exception cref="ZabbixNotFoundException">The template does not exist, or the copy can't be read back.</exception>
    /// <exception cref="ZabbixApiException">The server refused the read, the export or the import.</exception>
    /// <exception cref="System.Net.Http.HttpRequestException">A request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">A reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">A reply is not the API's answer to its request, or the template was read without its technical name.</exception>
    public virtual Task<ZabbixTemplate> CopyAsync(ZabbixTemplateId templateId, string newName, CancellationToken cancellationToken = default)
        => CopyAsync(templateId, newName, CopyRules, cancellationToken);

    /// <summary>
    /// Copies a template to a new technical name on the same server, as <see cref="CopyAsync(ZabbixTemplateId, string, CancellationToken)"/>
    /// does, importing the copy under <paramref name="rules"/>: <see cref="OverwriteCopyRules"/> updates what exists of a
    /// template already named <paramref name="newName"/>.
    /// </summary>
    /// <param name="templateId">The id of the template to copy.</param>
    /// <param name="newName">The copy's technical and visible name.</param>
    /// <param name="rules">What each kind of object does when the copy names one that exists, or does not.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The copy, as <c>template.get</c> reads it by its new name.</returns>
    /// <exception cref="ArgumentException"><paramref name="newName"/> is <see langword="null"/>, empty or white space.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="rules"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixNotFoundException">The template does not exist, or the copy can't be read back.</exception>
    /// <exception cref="ZabbixApiException">The server refused the read, the export or the import.</exception>
    /// <exception cref="System.Net.Http.HttpRequestException">A request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">A reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">A reply is not the API's answer to its request, or the template was read without its technical name.</exception>
    public virtual Task<ZabbixTemplate> CopyAsync(ZabbixTemplateId templateId, string newName, ZabbixConfigurationImportRuleRequest rules, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        ArgumentNullException.ThrowIfNull(rules);
        return CopyCoreAsync(templateId, newName, rules, cancellationToken);
    }

    private async Task<ZabbixTemplate> CopyCoreAsync(ZabbixTemplateId templateId, string newName, ZabbixConfigurationImportRuleRequest rules, CancellationToken cancellationToken)
    {
        ZabbixClient root = Owner ?? throw new InvalidOperationException("The client was built for mocking, and this member is not overridden.");
        root.ThrowIfDisposed();
        ZabbixTemplate source = (await GetAsync(new ZabbixTemplateGetParameters { TemplateIds = [templateId] }, cancellationToken).ConfigureAwait(false)) is [{ } found, ..]
            ? found
            : throw ZabbixNotFoundException.ForId("template", templateId.Value);
        string name = source.HostName ?? throw new InvalidDataException($"The server answered the read of template {templateId} without its technical name.");
        ZabbixConfigurationDocument document = await root.Configuration.ExportDocumentAsync(new ZabbixConfigurationExportOptionRequest { Templates = [templateId] }, cancellationToken).ConfigureAwait(false);
        // The server's own export: a secret that reads as the placeholder is the value the server holds, and the copy keeps it.
        await root.Configuration.ImportDocumentAsync(document.RenameTemplate(name, newName), rules, allowRedacted: true, cancellationToken).ConfigureAwait(false);
        return (await GetAsync(new ZabbixTemplateGetParameters { Filter = new() { HostName = [newName] } }, cancellationToken).ConfigureAwait(false)) is [{ } copy, ..]
            ? copy
            : throw ZabbixNotFoundException.ForName("template", newName);
    }
}
