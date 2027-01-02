// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.Testing;

/// <summary>Represents one call a <see cref="FakeZabbixApi"/> was sent: the method and what the client sent as its parameters.</summary>
/// <remarks>Two calls are equal when their methods are and their parameters hold the same JSON (<see cref="JsonElement.DeepEquals"/>).</remarks>
public sealed record ZabbixApiCall
{
    /// <summary>Gets the API method called, such as <see cref="ZabbixApiMethod.HostGet"/>.</summary>
    public required ZabbixApiMethod Method { get; init; }

    /// <summary>Gets the call's <c>params</c>, as the client wrote them; undefined when the call carried none.</summary>
    public required JsonElement Parameters { get; init; }

    /// <summary>
    /// Reads the call's parameters as the request record the client wrote them from, such as <c>ZabbixHostGetParameters</c>,
    /// so a test compares typed fields and not wire names.
    /// </summary>
    /// <typeparam name="T">The request record: a type of the API model <see cref="ZabbixJson.Options"/> reads.</typeparam>
    /// <returns>The parameters, read through <see cref="ZabbixJson.Options"/>.</returns>
    /// <exception cref="InvalidOperationException">The call carried no parameters.</exception>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> isn't a type <see cref="ZabbixJson.Options"/> can read.</exception>
    /// <exception cref="JsonException">The parameters aren't a <typeparamref name="T"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// ZabbixHostGetParameters get = api.Calls
    ///     .Single(call =&gt; call.Method == ZabbixApiMethod.HostGet)
    ///     .ParametersAs&lt;ZabbixHostGetParameters&gt;();
    /// </code>
    /// </example>
    public T ParametersAs<T>()
    {
        if (Parameters.ValueKind == JsonValueKind.Undefined) throw new InvalidOperationException($"The {Method} call carried no parameters.");
        var info = (JsonTypeInfo<T>)ZabbixJson.Options.GetTypeInfo(typeof(T));
        return Parameters.Deserialize(info) ?? throw new JsonException($"The {Method} call's parameters are null.");
    }

    /// <summary>Whether <paramref name="other"/> is a call of the same method with the same parameters.</summary>
    /// <param name="other">The other call.</param>
    /// <returns><see langword="true"/> when the methods are equal and the parameters hold the same JSON.</returns>
    public bool Equals(ZabbixApiCall? other)
        => other is not null && Method == other.Method
           && (Parameters.ValueKind == JsonValueKind.Undefined || other.Parameters.ValueKind == JsonValueKind.Undefined
               ? Parameters.ValueKind == other.Parameters.ValueKind
               : JsonElement.DeepEquals(Parameters, other.Parameters));

    /// <inheritdoc/>
    // Consistent with DeepEquals, which equates 1 and 1.0: the parameters count by their kind alone.
    public override int GetHashCode() => HashCode.Combine(Method, Parameters.ValueKind);
}
