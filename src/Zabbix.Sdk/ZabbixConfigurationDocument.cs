// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Community.Zabbix;

/// <summary>
/// Represents a configuration document in JSON, the format the API and the SDK read: what <c>configuration.export</c>
/// writes and <c>configuration.import</c> reads. Merge the exports of several batches into one, redact the plaintext
/// secrets it carries, or rename a host or a template in it; <see cref="ToString"/> is its text.
/// </summary>
/// <remarks>
/// <para>
/// The document keeps its text as it was read: <see cref="Parse"/> and <see cref="ToString"/> give back the same text, and
/// <see cref="Redact"/> changes nothing but the secrets' values. A merge writes each element as the server wrote it, never
/// re-serialized. A renamed document is written again, compact.
/// </para>
/// <para>
/// The SDK reads no YAML or XML: a document in either is exported, imported or kept as its text, with
/// <see cref="ZabbixConfigurationExportRequest"/> and <see cref="ZabbixConfigurationImportRequest"/>.
/// </para>
/// </remarks>
public sealed class ZabbixConfigurationDocument
{
    private const string ExportRoot = "zabbix_export";

    private readonly string _json;
    private readonly List<(int Start, int End)> _secrets;
    private readonly int _redacted;

    private ZabbixConfigurationDocument(string json, List<(int Start, int End)> secrets, int redacted)
    {
        _json = json;
        _secrets = secrets;
        _redacted = redacted;
    }

    /// <summary>
    /// Gets the field names a secret is written under in a configuration document: every wire field of the API that holds a
    /// password, a passphrase, a key or a token, such as a host's <c>ipmi_password</c>, an SNMPv3 interface's
    /// <c>authpassphrase</c> or a media type's <c>client_secret</c>.
    /// </summary>
    /// <remarks>
    /// The same names <see cref="Redact"/> redacts in JSON, for a caller that redacts a document in another format;
    /// <see cref="IsPlaintextSecret(string?)"/> says which of their values it redacts.
    /// </remarks>
    public static IReadOnlySet<string> SecretFields => ZabbixConfigurationSecrets.Fields;

    /// <summary>
    /// Gets how many plaintext secrets the document carries: values of <see cref="SecretFields"/> that
    /// <see cref="IsPlaintextSecret(string?)"/> says are secrets.
    /// </summary>
    public int SecretCount => _secrets.Count;

    /// <summary>
    /// Gets how many values of <see cref="SecretFields"/> are the placeholder <see cref="Redact"/> writes,
    /// <c>"***REDACTED***"</c>: a document that holds one is refused by
    /// <see cref="ZabbixConfigurationClient.ImportDocumentAsync(ZabbixConfigurationDocument, CancellationToken)"/>, since the
    /// import would write the placeholder over the secret.
    /// </summary>
    public int RedactedSecretCount => _redacted;

    /// <summary>
    /// Gets whether <paramref name="value"/>, the text of one of <see cref="SecretFields"/>, is a plaintext secret, one
    /// <see cref="Redact"/> replaces: not when it is <see langword="null"/> or empty (an unset secret discloses nothing), one
    /// user or LLD macro and nothing else (<c>{$SNMP_COMMUNITY}</c>, <c>{$PASS: "db"}</c>, <c>{#SNMP_COMMUNITY}</c>: the
    /// macro's name discloses nothing, and an import needs it), or the placeholder <see cref="Redact"/> writes.
    /// </summary>
    /// <param name="value">The field's text.</param>
    /// <returns>Whether the value is a secret to redact.</returns>
    public static bool IsPlaintextSecret(string? value) => ZabbixConfigurationSecrets.IsPlaintext(value);

    /// <summary>
    /// Gets whether a named value of the export is a plaintext secret: a webhook's or a script item's parameter, a header or a
    /// text macro whose name's last word names one (<c>slack_bot_token</c>, <c>{$DB.PASSWORD}</c>, <c>Authorization</c>), and
    /// whose value is neither empty, a macro, nor a <c>&lt;placeholder&gt;</c>.
    /// </summary>
    /// <param name="name">The parameter's, the header's or the macro's name.</param>
    /// <param name="value">The value kept under that name.</param>
    /// <returns><see langword="true"/> when the value is one to redact.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    public static bool IsPlaintextSecret(string name, string? value)
    {
        ArgumentNullException.ThrowIfNull(name);
        return ZabbixConfigurationSecrets.IsSecretName(name) && ZabbixConfigurationSecrets.IsPlaintext(value) && !ZabbixConfigurationSecrets.IsReference(value);
    }

    /// <summary>Reads a configuration document.</summary>
    /// <param name="json">The document's JSON text: a <c>configuration.export</c> answer, or JSON that carries its objects.</param>
    /// <returns>The document, which keeps <paramref name="json"/> as it is.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is <see langword="null"/>.</exception>
    /// <exception cref="JsonException"><paramref name="json"/> is not one well-formed JSON value.</exception>
    public static ZabbixConfigurationDocument Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        List<(int Start, int End)> secrets = ZabbixConfigurationSecrets.Find(json, out int redacted);
        return new ZabbixConfigurationDocument(json, secrets, redacted);
    }

    /// <summary>
    /// Merges documents into one, as the exports of several batches merge: the sections of <c>zabbix_export</c> in the order
    /// they first appear, a scalar (<c>version</c>) kept from the first document that has it, and a list (<c>hosts</c>,
    /// <c>templates</c>, …) the union of its elements compared by their exact text, so an object every batch repeats (a
    /// group) is written once.
    /// </summary>
    /// <param name="documents">The documents, each with a <c>zabbix_export</c> root.</param>
    /// <returns>One document, compact.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="documents"/> or one of them is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">A document has no <c>zabbix_export</c> object.</exception>
    public static ZabbixConfigurationDocument Merge(IEnumerable<ZabbixConfigurationDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        List<string> order = [];
        Dictionary<string, string> scalars = new(StringComparer.Ordinal);
        Dictionary<string, List<string>> lists = new(StringComparer.Ordinal);
        Dictionary<string, HashSet<string>> seen = new(StringComparer.Ordinal);
        foreach (ZabbixConfigurationDocument document in documents)
        {
            ArgumentNullException.ThrowIfNull(document, nameof(documents));
            using JsonDocument parsed = JsonDocument.Parse(document._json);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object
                || !parsed.RootElement.TryGetProperty(ExportRoot, out JsonElement export)
                || export.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("A document to merge has no zabbix_export object: it is not a configuration export.");
            }
            foreach (JsonProperty section in export.EnumerateObject())
            {
                if (section.Value.ValueKind == JsonValueKind.Array)
                {
                    if (!lists.TryGetValue(section.Name, out List<string>? list))
                    {
                        if (!scalars.ContainsKey(section.Name)) order.Add(section.Name);
                        lists[section.Name] = list = [];
                        seen[section.Name] = new HashSet<string>(StringComparer.Ordinal);
                    }
                    foreach (JsonElement element in section.Value.EnumerateArray())
                    {
                        string text = element.GetRawText();
                        if (seen[section.Name].Add(text)) list.Add(text);
                    }
                }
                else
                {
                    if (!scalars.ContainsKey(section.Name) && !lists.ContainsKey(section.Name)) order.Add(section.Name);
                    scalars.TryAdd(section.Name, section.Value.GetRawText());
                }
            }
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject(ExportRoot);
            foreach (string section in order)
            {
                writer.WritePropertyName(section);
                if (scalars.TryGetValue(section, out string? scalar))
                {
                    writer.WriteRawValue(scalar, skipInputValidation: true);
                    continue;
                }
                writer.WriteStartArray();
                foreach (string element in lists[section]) writer.WriteRawValue(element, skipInputValidation: true);
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Parse(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    /// <summary>
    /// Gets the document with the value of every plaintext secret replaced by <c>"***REDACTED***"</c>, the rest of its text
    /// as it is; this document when it carries none. The redacted document is for reading, not for import
    /// (<see cref="RedactedSecretCount"/>).
    /// </summary>
    /// <returns>The redacted document.</returns>
    public ZabbixConfigurationDocument Redact()
        => _secrets.Count == 0 ? this : new ZabbixConfigurationDocument(ZabbixConfigurationSecrets.Redact(_json, _secrets), [], _redacted + _secrets.Count);

    /// <summary>
    /// Gets the document with a host renamed: its technical and visible name, and every reference to it (a graph item's or a
    /// widget's host, and the <c>/name/key</c> of a trigger expression, a calculated item's formula and an event name's
    /// expression macro).
    /// </summary>
    /// <param name="from">The host's technical name.</param>
    /// <param name="to">The new technical and visible name.</param>
    /// <returns>The renamed document, compact.</returns>
    /// <exception cref="ArgumentException"><paramref name="from"/> or <paramref name="to"/> is <see langword="null"/>, empty or white space.</exception>
    /// <exception cref="InvalidDataException">The document has no <c>zabbix_export</c> root, or no single host named <paramref name="from"/>.</exception>
    public ZabbixConfigurationDocument RenameHost(string from, string to)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        return Parse(ZabbixExportRename.Rename(_json, "hosts", "host", from, to));
    }

    /// <summary>
    /// Gets the document with a template renamed: its technical and visible name, every reference to it, and every UUID in
    /// the document but the groups', since the import matches a template and its parts by UUID before name, so a copy that
    /// kept them would be taken for the source.
    /// </summary>
    /// <param name="from">The template's technical name.</param>
    /// <param name="to">The new technical and visible name.</param>
    /// <returns>The renamed document, compact.</returns>
    /// <exception cref="ArgumentException"><paramref name="from"/> or <paramref name="to"/> is <see langword="null"/>, empty or white space.</exception>
    /// <exception cref="InvalidDataException">The document has no <c>zabbix_export</c> root, or no single template named <paramref name="from"/>.</exception>
    public ZabbixConfigurationDocument RenameTemplate(string from, string to)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        return Parse(ZabbixExportRename.Rename(_json, "templates", "template", from, to));
    }

    /// <summary>Returns the document's JSON text.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => _json;
}
