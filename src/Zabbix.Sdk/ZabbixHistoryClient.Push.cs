// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix;

// history.push from the SDK's own value type (ADR 0018, section 4): the value the sender frames and an agent produces is
// the value the API takes, so a caller writes no JSON. The generated request stays for the raw case.
public partial class ZabbixHistoryClient
{
    /// <summary>The clock a typed value is stamped by: the client's own <see cref="TimeProvider"/>.</summary>
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>
    /// <c>history.push</c> for <paramref name="values"/> (writes): each is sent as its <c>host</c>, <c>key</c>,
    /// <c>value</c>, <c>clock</c> and <c>ns</c>, the value as its text, which the API's <c>mixed</c> value takes for every
    /// value type.
    /// </summary>
    /// <param name="values">The values to store, each of a trapper or HTTP agent item that allows them.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The server's answer: <see cref="ZabbixHistoryPushResult.Values"/> has a row per value, in the order sent, with an
    /// <see cref="ZabbixHistoryPushResultValue.Error"/> where the server refused that value.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> or one of its values is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// A value is of an item that was not supported (<see cref="ZabbixValue.IsSupported"/> is <see langword="false"/>): its
    /// text is a reason, which <c>history.push</c> would store as the value. Or a value's text holds a lone surrogate.
    /// </exception>
    /// <exception cref="ZabbixApiException">The server answered <c>history.push</c> with an error.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="JsonException">The result is not what the model reads.</exception>
    /// <remarks>
    /// A value the server refuses doesn't throw: its row says why, and the other values are stored. The method is a
    /// write, so it is never sent twice. For an item by its id, or a value as JSON, send a
    /// <see cref="Requests.ZabbixHistoryPushRequest"/>.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// ZabbixHistoryPushResult result = await zabbix.History.PushAsync(
    /// [
    ///     new ZabbixValue("web-01", "orders.pending", 42, DateTimeOffset.UtcNow.AddMinutes(-5)),
    ///     new ZabbixValue("web-01", "orders.pending", 40, DateTimeOffset.UtcNow),
    /// ]);
    /// </code>
    /// </example>
    public virtual Task<ZabbixHistoryPushResult> PushAsync(IEnumerable<ZabbixValue> values, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        List<Requests.ZabbixHistoryPushRequest> requests = [];
        foreach (ZabbixValue value in values) requests.Add(Request(value, nameof(values)));
        return PushAsync(requests, cancellationToken);
    }

    /// <summary>
    /// <c>history.push</c> for one value of a typed item, observed now by the client's clock (writes): the value is written
    /// as its key writes it, as <see cref="ZabbixValue.From{T}(string, ZabbixItemKey{T}, T, DateTimeOffset)"/> does.
    /// </summary>
    /// <typeparam name="T">The item's value type.</typeparam>
    /// <param name="hostName">The technical name of the host the item is on.</param>
    /// <param name="key">The item's typed key.</param>
    /// <param name="value">The value to store.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The server's answer, with one row for the value: an <see cref="ZabbixHistoryPushResultValue.Error"/> when the server refused it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="hostName"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN or infinite.</exception>
    /// <exception cref="ArgumentException">The value's text holds a lone surrogate.</exception>
    /// <exception cref="ZabbixApiException">The server answered <c>history.push</c> with an error.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="JsonException">The result is not what the model reads.</exception>
    /// <example>
    /// <code language="csharp">
    /// static readonly ZabbixItemKey&lt;ulong&gt; Pending = new("orders.pending");
    ///
    /// await zabbix.History.PushAsync("web-01", Pending, 42UL);
    /// </code>
    /// </example>
    public virtual Task<ZabbixHistoryPushResult> PushAsync<T>(string hostName, ZabbixItemKey<T> key, T value, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
    {
        ArgumentNullException.ThrowIfNull(hostName);
        return PushAsync([ZabbixValue.From(hostName, key, value, Time.GetUtcNow())], cancellationToken);
    }

    // The value as the generated request writes it: host, key, value, clock, ns. The text goes as a JSON string through the
    // source-generated contract; the clock is the value's own, to the nanosecond, not its DateTimeOffset's 100 ns.
    private static Requests.ZabbixHistoryPushRequest Request(ZabbixValue value, string parameter)
    {
        if (value is null) throw new ArgumentNullException(parameter, "A value in the list is null.");
        if (!value.IsSupported)
            throw new ArgumentException("A value is of an item that was not supported: history.push would store its reason as the value.", parameter);
        // a lone surrogate would become U+FFFD inside the element, past the envelope's check
        ZabbixText.ThrowIfLoneSurrogate(value.Value, parameter);
        return new Requests.ZabbixHistoryPushRequest(JsonSerializer.SerializeToElement(value.Value, ZabbixApiJson.Default.String))
        {
            HostName = value.HostName,
            Key = value.Key,
            ClockSeconds = value.Instant.Seconds,
            ClockNanoseconds = value.Instant.Nanoseconds,
        };
    }
}
