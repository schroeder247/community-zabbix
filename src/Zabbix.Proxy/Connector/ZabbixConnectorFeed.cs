// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.Connector;

/// <summary>
/// Reads a Zabbix connector's newline-delimited JSON stream (one item value or one event per line) as records. The
/// endpoint the connector posts it to is <see cref="ZabbixConnectorEndpointRouteBuilderExtensions"/>' <c>MapZabbixConnector</c>.
/// </summary>
/// <remarks>
/// Named apart from the generated <c>ZabbixConnector</c> (the API's <c>connector</c> object). Lines are read as
/// top-level JSON values, each into the <see cref="ZabbixConnectorRecord"/> its fields name.
/// <para>
/// Its methods keep no state, so any thread may call them at the same time.
/// </para>
/// </remarks>
public static class ZabbixConnectorFeed
{
    private static readonly JsonTypeInfo<ZabbixConnectorRecord> s_record = ZabbixConnectorJson.Default.ZabbixConnectorRecord;

    /// <summary>One line as a record; <see cref="JsonException"/> when it is neither an item value nor an event.</summary>
    /// <param name="line">The JSON.</param>
    /// <returns>The record.</returns>
    /// <exception cref="JsonException">The line isn't a connector record.</exception>
    public static ZabbixConnectorRecord Parse(ReadOnlySpan<byte> line)
        => JsonSerializer.Deserialize(line, s_record) ?? throw new JsonException("A connector line is an object, not null.");

    /// <summary>The records in a body of NDJSON, as they arrive.</summary>
    /// <param name="body">The stream.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>The records, in the order of their lines.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is <see langword="null"/>.</exception>
    /// <exception cref="JsonException">While reading: a line isn't a connector record.</exception>
    public static IAsyncEnumerable<ZabbixConnectorRecord> ReadAsync(Stream body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return ReadCoreAsync(body, cancellationToken);
    }

    private static async IAsyncEnumerable<ZabbixConnectorRecord> ReadCoreAsync(Stream body, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (ZabbixConnectorRecord? record in JsonSerializer.DeserializeAsyncEnumerable(body, s_record, topLevelValues: true, cancellationToken).ConfigureAwait(false))
            yield return record ?? throw new JsonException("A connector line is an object, not null.");
    }

    /// <summary>The records in a text of NDJSON — for a file or a test; <see cref="JsonException"/> at the first bad line.</summary>
    /// <param name="ndjson">The lines.</param>
    /// <returns>The records, in the order of their lines.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ndjson"/> is <see langword="null"/>.</exception>
    /// <exception cref="JsonException">A line isn't a connector record.</exception>
    public static IReadOnlyList<ZabbixConnectorRecord> Parse(string ndjson)
    {
        ArgumentNullException.ThrowIfNull(ndjson);
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(ndjson), new JsonReaderOptions { AllowMultipleValues = true });
        var records = new List<ZabbixConnectorRecord>();
        while (reader.Read())
            records.Add(JsonSerializer.Deserialize(ref reader, s_record) ?? throw new JsonException("A connector line is an object, not null."));
        return records;
    }
}
