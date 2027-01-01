// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;

namespace Community.Zabbix;

// A configuration export and import as one document (ADR 0023, section 2): what a script does with Export- and
// Import-ZbxConfiguration, a program does with the same calls. The generated ExportAsync and ImportAsync stay for a
// document in another format, or text sent as it is.
public partial class ZabbixConfigurationClient
{
    /// <summary>
    /// How many hosts and templates one <c>configuration.export</c> call carries by default. Against the stock
    /// frontend's 128M PHP <c>memory_limit</c>, the stock templates 50 at a time export on 7.0.31 and 8.0.0rc1 (2.9/3.2 MB
    /// of JSON), 100 at a time exhaust it on 7.0.31 (HTTP 500, "Allowed memory size … exhausted" in
    /// <c>CConfigurationExport.php</c>), all of them at once on both. <c>Export-ZbxConfiguration -BatchSize</c> defaults
    /// to the same number.
    /// </summary>
    internal const int DefaultExportBatchSize = 20;

    /// <summary>
    /// Exports <paramref name="options"/> as one document in JSON, its hosts and templates 20 at a time
    /// (<c>configuration.export</c>, reads): the number <c>Export-ZbxConfiguration -BatchSize</c> defaults to, which the
    /// stock frontend's PHP memory limit exports.
    /// </summary>
    /// <param name="options">What to export: hosts, templates, groups, maps and the other objects, by id.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The document; the server's own text when one call exported it all.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixApiException">The server answered a <c>configuration.export</c> with an error.</exception>
    /// <exception cref="HttpRequestException">A request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">A reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">A reply is not the API's answer to its request, or the exports of several batches have no <c>zabbix_export</c> root to merge.</exception>
    /// <exception cref="JsonException">The server answered text that is not JSON.</exception>
    public virtual Task<ZabbixConfigurationDocument> ExportDocumentAsync(ZabbixConfigurationExportOptionRequest options, CancellationToken cancellationToken = default)
        => ExportDocumentAsync(options, DefaultExportBatchSize, cancellationToken);

    /// <summary>
    /// Exports <paramref name="options"/> as one document in JSON, its hosts and templates <paramref name="batchSize"/> at a
    /// time (<c>configuration.export</c>, reads): the first call carries every other option too, and the answers merge into
    /// one document (<see cref="ZabbixConfigurationDocument.Merge"/>).
    /// </summary>
    /// <param name="options">What to export: hosts, templates, groups, maps and the other objects, by id.</param>
    /// <param name="batchSize">Hosts and templates per call; lower it when the server's PHP memory limit is tight.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The document; the server's own text when one call exported it all.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="batchSize"/> is zero or negative.</exception>
    /// <exception cref="ZabbixApiException">The server answered a <c>configuration.export</c> with an error.</exception>
    /// <exception cref="HttpRequestException">A request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">A reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">A reply is not the API's answer to its request, or the exports of several batches have no <c>zabbix_export</c> root to merge.</exception>
    /// <exception cref="JsonException">The server answered text that is not JSON.</exception>
    public virtual Task<ZabbixConfigurationDocument> ExportDocumentAsync(ZabbixConfigurationExportOptionRequest options, int batchSize, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        return ExportDocumentCoreAsync(options, batchSize, cancellationToken);
    }

    private async Task<ZabbixConfigurationDocument> ExportDocumentCoreAsync(ZabbixConfigurationExportOptionRequest options, int batchSize, CancellationToken cancellationToken)
    {
        IReadOnlyList<ulong> templates = [.. (options.Templates ?? []).Select(id => id.Value)];
        IReadOnlyList<ulong> hosts = [.. (options.Hosts ?? []).Select(id => id.Value)];
        if (templates.Count + hosts.Count <= batchSize)
            return ZabbixConfigurationDocument.Parse(await ExportAsync(new ZabbixConfigurationExportRequest(ZabbixConfigurationFormat.Json, options), cancellationToken).ConfigureAwait(false));

        var documents = new List<ZabbixConfigurationDocument>();
        IEnumerable<(bool Template, ulong Id)> members = templates.Select(id => (true, id)).Concat(hosts.Select(id => (false, id)));
        foreach ((bool Template, ulong Id)[] batch in members.Chunk(batchSize))
        {
            ZabbixTemplateId[] batchTemplates = [.. batch.Where(member => member.Template).Select(member => member.Id)];
            ZabbixHostId[] batchHosts = [.. batch.Where(member => !member.Template).Select(member => member.Id)];
            ZabbixConfigurationExportOptionRequest part = documents.Count == 0
                ? options with { Templates = batchTemplates.Length == 0 ? null : batchTemplates, Hosts = batchHosts.Length == 0 ? null : batchHosts }
                : new ZabbixConfigurationExportOptionRequest { Templates = batchTemplates.Length == 0 ? null : batchTemplates, Hosts = batchHosts.Length == 0 ? null : batchHosts };
            string text = await ExportAsync(new ZabbixConfigurationExportRequest(ZabbixConfigurationFormat.Json, part), cancellationToken).ConfigureAwait(false);
            documents.Add(ZabbixConfigurationDocument.Parse(text));
        }
        return ZabbixConfigurationDocument.Merge(documents);
    }

    /// <summary>
    /// Imports <paramref name="document"/> in JSON (<c>configuration.import</c>, writes) under
    /// <see cref="ZabbixConfigurationImportRuleRequest.CreateAndUpdate"/>: creating what is missing and updating what
    /// exists, for every kind of object each supported version imports; it deletes nothing. Dashboards and global regular
    /// expressions, which only 8.0 imports, take the rules of the overload that names them. A document whose secrets were
    /// redacted is refused (<see cref="ZabbixConfigurationDocument.RedactedSecretCount"/>).
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What the server answered: nothing unless the request asks for the missing objects.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="document"/> holds a secret redacted to <c>"***REDACTED***"</c> (<see cref="ZabbixConfigurationDocument.Redact"/>),
    /// which the import would write over the real one; nothing is sent.
    /// </exception>
    /// <exception cref="ZabbixApiException">The server refused the import, or a part of it.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="JsonException">The result is not what the model reads.</exception>
    public virtual Task<ZabbixConfigurationImportResult> ImportDocumentAsync(ZabbixConfigurationDocument document, CancellationToken cancellationToken = default)
        => ImportDocumentAsync(document, ZabbixConfigurationImportRuleRequest.CreateAndUpdate, cancellationToken);

    /// <summary>
    /// Imports <paramref name="document"/> in JSON (<c>configuration.import</c>, writes) under
    /// <see cref="ZabbixConfigurationImportRuleRequest.CreateAndUpdate"/>, and with <paramref name="allowRedacted"/> a
    /// document whose secrets were redacted too: each of its objects then has the placeholder <c>"***REDACTED***"</c> as
    /// that secret, a created object and an existing one, until the secret is set again.
    /// </summary>
    /// <param name="document">The document to import, read from a file or exported.</param>
    /// <param name="allowRedacted">
    /// Whether to import a document that holds a redacted secret (<see cref="ZabbixConfigurationDocument.RedactedSecretCount"/>);
    /// <see langword="false"/> refuses one.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What the server answered: nothing unless the request asks for the missing objects.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="allowRedacted"/> is <see langword="false"/> and <paramref name="document"/> holds a secret redacted to
    /// <c>"***REDACTED***"</c>; nothing is sent.
    /// </exception>
    /// <exception cref="ZabbixApiException">The server refused the import, or a part of it.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="JsonException">The result is not what the model reads.</exception>
    public virtual Task<ZabbixConfigurationImportResult> ImportDocumentAsync(ZabbixConfigurationDocument document, bool allowRedacted, CancellationToken cancellationToken = default)
        => ImportDocumentAsync(document, ZabbixConfigurationImportRuleRequest.CreateAndUpdate, allowRedacted, cancellationToken);

    /// <summary>
    /// Imports <paramref name="document"/> in JSON under <paramref name="rules"/> (<c>configuration.import</c>, writes). A
    /// document whose secrets were redacted is refused (<see cref="ZabbixConfigurationDocument.RedactedSecretCount"/>).
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="rules">What each kind of object does when the document names one that exists, or does not.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What the server answered: nothing unless the request asks for the missing objects.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> or <paramref name="rules"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="document"/> holds a secret redacted to <c>"***REDACTED***"</c> (<see cref="ZabbixConfigurationDocument.Redact"/>),
    /// which the import would write over the real one; nothing is sent.
    /// </exception>
    /// <exception cref="ZabbixApiException">The server refused the import, or a part of it.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="JsonException">The result is not what the model reads.</exception>
    public virtual Task<ZabbixConfigurationImportResult> ImportDocumentAsync(ZabbixConfigurationDocument document, ZabbixConfigurationImportRuleRequest rules, CancellationToken cancellationToken = default)
        => ImportDocumentAsync(document, rules, allowRedacted: false, cancellationToken);

    /// <summary>
    /// Imports <paramref name="document"/> in JSON under <paramref name="rules"/> (<c>configuration.import</c>, writes), and
    /// with <paramref name="allowRedacted"/> a document whose secrets were redacted too: each of its objects then has the
    /// placeholder <c>"***REDACTED***"</c> as that secret, a created object and, where a rule updates what exists, an
    /// existing one, until the secret is set again.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="rules">What each kind of object does when the document names one that exists, or does not.</param>
    /// <param name="allowRedacted">
    /// Whether to import a document that holds a redacted secret (<see cref="ZabbixConfigurationDocument.RedactedSecretCount"/>);
    /// <see langword="false"/> refuses one.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What the server answered: nothing unless the request asks for the missing objects.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> or <paramref name="rules"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="allowRedacted"/> is <see langword="false"/> and <paramref name="document"/> holds a secret redacted to
    /// <c>"***REDACTED***"</c>; nothing is sent.
    /// </exception>
    /// <exception cref="ZabbixApiException">The server refused the import, or a part of it.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="JsonException">The result is not what the model reads.</exception>
    public virtual Task<ZabbixConfigurationImportResult> ImportDocumentAsync(ZabbixConfigurationDocument document, ZabbixConfigurationImportRuleRequest rules, bool allowRedacted, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(rules);
        if (!allowRedacted && document.RedactedSecretCount > 0)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture, $"The document holds {document.RedactedSecretCount} secret(s) redacted to \"***REDACTED***\" (ZabbixConfigurationDocument.Redact writes them): the import would write that text over each real secret, or give a new object it as its secret. Import the unredacted document, or pass allowRedacted: true to import the placeholders as they are."),
                nameof(document));
        }
        return ImportAsync(new ZabbixConfigurationImportRequest(ZabbixConfigurationFormat.Json, document.ToString(), rules), cancellationToken);
    }
}
