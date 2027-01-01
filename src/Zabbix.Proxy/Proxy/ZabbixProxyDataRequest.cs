// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Proxy;

/// <summary>
/// <c>proxy data</c>: a page of history, discovery, auto-registration, interface availability and task results — or, with
/// every list empty, the probe a held proxy sends, which carries no <c>history data</c> key because a server with uploads
/// disabled refuses any request that has one (<c>proxy_data_no_history</c>). An active proxy names itself
/// (<see cref="Request"/>, <see cref="Host"/>); a passive proxy's page, pulled by the server, carries neither
/// (<c>send_proxy_data</c>).
/// </summary>
public sealed record ZabbixProxyDataRequest
{
    /// <summary>Initializes a request.</summary>
    /// <param name="request">The request's name, <c>proxy data</c>, for an active proxy; <see langword="null"/> for a passive one.</param>
    /// <param name="host">The proxy's name, for an active proxy; <see langword="null"/> for a passive one.</param>
    /// <param name="session">The session the server de-duplicates the history on.</param>
    /// <param name="history">The values.</param>
    /// <param name="discovery">The discovery check results.</param>
    /// <param name="autoregistration">The unknown active-agent hosts offered for registration.</param>
    /// <param name="availability">The interface availability changes.</param>
    /// <param name="tasks">The task results.</param>
    /// <param name="more">Whether more waits behind the page; <see cref="ZabbixProxyBacklog.None"/> when nothing does, and the tag is then left out.</param>
    /// <param name="version">The protocol version the proxy announces.</param>
    /// <param name="clock">When the page was sent, to 100 ns.</param>
    /// <param name="proxyDelay">How long the oldest value left behind has waited, to the second; <see langword="null"/> when none has.</param>
    public ZabbixProxyDataRequest(string? request, string? host, string session, IReadOnlyList<ZabbixProxyHistoryItem>? history, IReadOnlyList<ZabbixProxyDiscoveryItem>? discovery,
        IReadOnlyList<ZabbixProxyAutoregistrationItem>? autoregistration, IReadOnlyList<ZabbixProxyAvailabilityItem>? availability, IReadOnlyList<ZabbixProxyTaskResult>? tasks,
        ZabbixProxyBacklog more, Version version, DateTimeOffset clock, TimeSpan? proxyDelay)
        : this(request, host, session, history, discovery, autoregistration, availability, tasks, more, version, proxyDelay)
    {
        Exact = ZabbixClock.FromDateTimeOffset(clock);
    }

    [JsonConstructor]
    internal ZabbixProxyDataRequest(string? request, string? host, string session, IReadOnlyList<ZabbixProxyHistoryItem>? history, IReadOnlyList<ZabbixProxyDiscoveryItem>? discovery,
        IReadOnlyList<ZabbixProxyAutoregistrationItem>? autoregistration, IReadOnlyList<ZabbixProxyAvailabilityItem>? availability, IReadOnlyList<ZabbixProxyTaskResult>? tasks,
        ZabbixProxyBacklog more, Version version, TimeSpan? proxyDelay)
    {
        Request = request;
        Host = host;
        Session = session;
        History = history;
        Discovery = discovery;
        Autoregistration = autoregistration;
        Availability = availability;
        Tasks = tasks;
        More = more;
        Version = version;
        ProxyDelay = proxyDelay;
    }

    /// <summary>Gets the request's name, <c>proxy data</c>, for an active proxy; <see langword="null"/> for a passive one.</summary>
    [JsonPropertyName("request")]
    public string? Request { get; init; }

    /// <summary>Gets the proxy's name, for an active proxy; <see langword="null"/> for a passive one.</summary>
    [JsonPropertyName("host")]
    public string? Host { get; init; }

    /// <summary>Gets the session the server de-duplicates the history on.</summary>
    [JsonPropertyName("session")]
    public string Session { get; init; }

    /// <summary>Gets the values.</summary>
    [JsonPropertyName("history data")]
    public IReadOnlyList<ZabbixProxyHistoryItem>? History { get; init; }

    /// <summary>Gets the discovery check results.</summary>
    [JsonPropertyName("discovery data")]
    public IReadOnlyList<ZabbixProxyDiscoveryItem>? Discovery { get; init; }

    /// <summary>Gets the unknown active-agent hosts offered for registration.</summary>
    [JsonPropertyName("auto registration")]
    public IReadOnlyList<ZabbixProxyAutoregistrationItem>? Autoregistration { get; init; }

    /// <summary>Gets the interface availability changes.</summary>
    [JsonPropertyName("interface availability")]
    public IReadOnlyList<ZabbixProxyAvailabilityItem>? Availability { get; init; }

    /// <summary>Gets whether hosts' active agents are available.</summary>
    [JsonPropertyName("host data")]
    public IReadOnlyList<ZabbixProxyHostAvailabilityItem>? HostAvailability { get; init; }

    /// <summary>Gets the task results.</summary>
    [JsonPropertyName("tasks")]
    public IReadOnlyList<ZabbixProxyTaskResult>? Tasks { get; init; }

    /// <summary>Gets whether more waits behind the page; <see cref="ZabbixProxyBacklog.None"/>, the tag left out, when nothing does.</summary>
    [JsonPropertyName("more")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ZabbixProxyBacklog More { get; init; }

    /// <summary>Gets the protocol version the proxy announces.</summary>
    [JsonPropertyName("version")]
    [JsonConverter(typeof(ZabbixVersionTextConverter))]
    public Version Version { get; init; }

    /// <summary>Gets when the page was sent, to 100 ns.</summary>
    [JsonIgnore]
    public DateTimeOffset Clock { get => Exact.ToDateTimeOffset(); init => Exact = ZabbixClock.FromDateTimeOffset(value); }

    /// <summary>Gets how long the oldest value left behind has waited, to the second; <see langword="null"/> when none has.</summary>
    [JsonPropertyName("proxy_delay")]
    [JsonConverter(typeof(ZabbixSecondsConverter))]
    public TimeSpan? ProxyDelay { get; init; }

    internal ZabbixClock Exact { get; init; }

    [JsonInclude]
    [JsonPropertyName("clock")]
    internal long ClockSeconds { get => Exact.Seconds; init => Exact = ZabbixClockFields.WithSeconds(Exact, value); }

    [JsonInclude]
    [JsonPropertyName("ns")]
    internal int ClockNanoseconds { get => Exact.Nanoseconds; init => Exact = ZabbixClockFields.WithNanoseconds(Exact, value, "ns"); }

    /// <summary>Whether <paramref name="other"/> is the same request: its lists element by element in order.</summary>
    /// <param name="other">The other request.</param>
    /// <returns><see langword="true"/> when the two requests are equal.</returns>
    public bool Equals(ZabbixProxyDataRequest? other)
        => other is not null && string.Equals(Request, other.Request, StringComparison.Ordinal) && string.Equals(Host, other.Host, StringComparison.Ordinal)
            && string.Equals(Session, other.Session, StringComparison.Ordinal)
            && ZabbixValueEquality.ListEqual(History, other.History) && ZabbixValueEquality.ListEqual(Discovery, other.Discovery)
            && ZabbixValueEquality.ListEqual(Autoregistration, other.Autoregistration) && ZabbixValueEquality.ListEqual(Availability, other.Availability)
            && ZabbixValueEquality.ListEqual(Tasks, other.Tasks) && ZabbixValueEquality.ListEqual(HostAvailability, other.HostAvailability) && More == other.More && Equals(Version, other.Version)
            && Exact == other.Exact && ProxyDelay == other.ProxyDelay;

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Session, StringComparer.Ordinal);
        ZabbixValueEquality.AddList(ref hash, History);
        ZabbixValueEquality.AddList(ref hash, Discovery);
        ZabbixValueEquality.AddList(ref hash, Autoregistration);
        ZabbixValueEquality.AddList(ref hash, Availability);
        ZabbixValueEquality.AddList(ref hash, Tasks);
        ZabbixValueEquality.AddList(ref hash, HostAvailability);
        hash.Add(Clock);
        return hash.ToHashCode();
    }
}
