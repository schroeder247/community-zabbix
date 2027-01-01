// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Community.Zabbix;

public partial class ZabbixEventClient
{
    /// <summary>
    /// <c>event.get</c> with <c>countOutput</c> and <c>groupBy: ["objectid"]</c>: how many events the parameters select,
    /// for each object (a trigger's id, for trigger events) that has any.
    /// </summary>
    /// <param name="parameters">What to count.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count of each object's events, by the object's id; an object with none is absent.</returns>
    /// <exception cref="ArgumentException">A grouped count sorts only by <c>objectid</c> or <c>rowscount</c>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="parameters"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixApiException">The server answered <c>event.get</c> with an error (<see cref="ZabbixApiException.Kind"/> classifies it).</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not a list of counts by object.</exception>
    /// <remarks><c>objectid</c> is the only column <c>event.get</c> groups by (<c>CEvent.php</c>, <c>$groupByColumns</c>).</remarks>
    public virtual Task<IReadOnlyDictionary<ulong, long>> CountByObjectAsync(ZabbixEventGetParameters parameters, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ZabbixGetConditions.ThrowIfEmptyList(parameters.Filter, nameof(parameters));
        if (parameters.Sort?.Any(static sort => sort.Field.Name is not ("objectid" or "rowscount")) == true)
            throw new ArgumentException("Grouped event counts can only be sorted by objectid or rowscount.", nameof(parameters));
        return CountByObjectCoreAsync(parameters, cancellationToken);
    }

    private async Task<IReadOnlyDictionary<ulong, long>> CountByObjectCoreAsync(ZabbixEventGetParameters parameters, CancellationToken cancellationToken)
    {
        JsonNode counting = ZabbixApiResults.Counting(parameters, ZabbixApiJson.Default.ZabbixEventGetParameters);
        counting["groupBy"] = new JsonArray("objectid");
        JsonElement result = await Transport.SendAsync("event.get", counting, ZabbixApiJson.Default.JsonNode, cancellationToken).ConfigureAwait(false);
        return ReadCountsByObject(result);
    }

    /// <summary>The rows of a grouped count: <c>[{"objectid": "13", "rowscount": "2"}, ...]</c>.</summary>
    /// <param name="result">The result the server answered.</param>
    /// <returns>The counts, by object id.</returns>
    /// <exception cref="InvalidDataException">The result is not a list of counts by object.</exception>
    internal static Dictionary<ulong, long> ReadCountsByObject(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Array) throw new InvalidDataException($"The event.get reply with groupBy is a {result.ValueKind}, not a list of counts.");
        var counts = new Dictionary<ulong, long>();
        foreach (JsonElement row in result.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("objectid", out JsonElement id) || !row.TryGetProperty("rowscount", out JsonElement count))
                throw new InvalidDataException("A row of the event.get reply with groupBy has no objectid or no rowscount.");
            counts[Number<ulong>(id)] = Number<long>(count);
        }
        return counts;
    }

    private static T Number<T>(JsonElement value)
        where T : IParsable<T>
        => value.ValueKind is JsonValueKind.String or JsonValueKind.Number
            && T.TryParse(value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText(), CultureInfo.InvariantCulture, out T? parsed)
            ? parsed
            : throw new InvalidDataException($"The event.get reply with groupBy has {value.GetRawText()} where it writes a number.");
}
