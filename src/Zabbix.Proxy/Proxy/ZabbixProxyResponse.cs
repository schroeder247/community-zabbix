// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Proxy;

/// <summary>What the server answers a <c>proxy data</c> or <c>proxy config</c> with.</summary>
public sealed record ZabbixProxyResponse
{
    /// <summary>Initializes a reply.</summary>
    /// <param name="response">The server's word: <c>success</c> or <c>failed</c>.</param>
    /// <param name="info">Why it failed, or what it took.</param>
    /// <param name="uploadDisabled">Whether the server has disabled history uploads (<c>"upload":"disabled"</c>).</param>
    /// <param name="version">The server's version, when it says it.</param>
    /// <param name="tasks">The tasks the server hands the proxy with its acknowledgement.</param>
    public ZabbixProxyResponse(string? response, string? info, bool uploadDisabled, Version? version, IReadOnlyList<ZabbixProxyTask>? tasks)
    {
        Response = response;
        Info = info;
        UploadDisabled = uploadDisabled;
        Version = version;
        Tasks = tasks;
    }

    /// <summary>Gets the server's word: <c>success</c> or <c>failed</c>.</summary>
    [JsonPropertyName("response")]
    public string? Response { get; init; }

    /// <summary>Gets why it failed, or what it took.</summary>
    [JsonPropertyName("info")]
    public string? Info { get; init; }

    /// <summary>
    /// Gets whether the server has disabled history uploads (<c>"upload":"disabled"</c>), which it says with a success (to a
    /// probe) or a failure (to a page); <see langword="false"/> when it says <c>enabled</c> or nothing.
    /// </summary>
    [JsonPropertyName("upload")]
    [JsonConverter(typeof(ZabbixUploadDisabledConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UploadDisabled { get; init; }

    /// <summary>Gets the server's version, when it says it.</summary>
    [JsonPropertyName("version")]
    [JsonConverter(typeof(ZabbixVersionTextConverter))]
    public Version? Version { get; init; }

    /// <summary>
    /// Gets the tasks the server hands the proxy with its acknowledgement: remote commands and forced checks among them;
    /// <see langword="null"/> when it hands none.
    /// </summary>
    [JsonPropertyName("tasks")]
    public IReadOnlyList<ZabbixProxyTask>? Tasks { get; init; }

    /// <summary>Whether the server took it.</summary>
    public bool IsSuccess => string.Equals(Response, "success", StringComparison.Ordinal);

    /// <summary>
    /// Gets whether the server refused the data because it does not support the version the proxy announced: a server
    /// takes the data of a proxy of its own major version, no newer than itself, and answers any other
    /// "current proxy version is not supported by server" without naming its own (<c>recv_proxy_data</c>).
    /// <see cref="ZabbixProxyUplink"/> asks for the server's version and sends the page again once; this is the answer
    /// when that did not help.
    /// </summary>
    [JsonIgnore]
    public bool IsVersionNotSupported => !IsSuccess && Info is { } info && info.Contains(VersionNotSupported, StringComparison.OrdinalIgnoreCase);

    /// <summary>The server's words for the data of a proxy whose version it does not support.</summary>
    internal const string VersionNotSupported = "current proxy version is not supported by server";


    /// <summary>How many tasks the server handed over with its acknowledgement.</summary>
    public int TaskCount => Tasks?.Count ?? 0;

    /// <summary>Whether <paramref name="other"/> is the same reply, its tasks element by element in order.</summary>
    /// <param name="other">The other reply.</param>
    /// <returns><see langword="true"/> when the two replies are equal.</returns>
    public bool Equals(ZabbixProxyResponse? other)
        => other is not null && string.Equals(Response, other.Response, StringComparison.Ordinal) && string.Equals(Info, other.Info, StringComparison.Ordinal)
            && UploadDisabled == other.UploadDisabled && Equals(Version, other.Version)
            && ZabbixValueEquality.ListEqual(Tasks, other.Tasks);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Response, StringComparer.Ordinal);
        hash.Add(Info, StringComparer.Ordinal);
        ZabbixValueEquality.AddList(ref hash, Tasks);
        return hash.ToHashCode();
    }
}
