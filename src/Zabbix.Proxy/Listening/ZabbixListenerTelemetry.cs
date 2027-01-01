// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using Community.Zabbix.Diagnostics;

namespace Community.Zabbix.Listening;

/// <summary>
/// Publishes the listener layer's traces and metrics (<see cref="ZabbixTelemetryNames.Listener"/>). One
/// server span per accepted connection (one framed request each, so the connection's span is the request's), closed with
/// the connection-duration sample in the same call; the connections open now; the connections refused before they were
/// served, by reason; the connections queued for a slot; the TLS handshakes in progress and how long each took. The names,
/// units and tags mirror what Kestrel's <c>ConnectionHandler</c> path would have published for free
/// (<c>kestrel.connection.duration</c>, <c>kestrel.active_connections</c>, <c>kestrel.rejected_connections</c>,
/// <c>kestrel.queued_connections</c>, <c>kestrel.tls_handshake.duration</c>, <c>kestrel.active_tls_handshakes</c>), under
/// the listener's own prefix because the listener owns its accept loop (see <see cref="ZabbixListener"/>).
/// </summary>
internal sealed class ZabbixListenerTelemetry : ZabbixLayerTelemetry
{
    /// <summary>The activity source and meter name.</summary>
    public const string Name = ZabbixTelemetryNames.Listener;

    /// <summary>The server span one connection opens.</summary>
    public const string RequestSpan = ZabbixTelemetryNames.Spans.ListenerRequest;

    /// <summary>How long a served connection lived, accept to close, in seconds; <c>error.type</c> on failure.</summary>
    public const string ConnectionDuration = ZabbixTelemetryNames.Instruments.ListenerConnectionDuration;

    /// <summary>The connections being served now.</summary>
    public const string ActiveConnections = ZabbixTelemetryNames.Instruments.ListenerActiveConnections;

    /// <summary>The connections refused before they were served, tagged <see cref="RejectionTag"/> and, as Kestrel's are, with the local endpoint (<see cref="Endpoint"/>).</summary>
    public const string RejectedConnections = ZabbixTelemetryNames.Instruments.ListenerRejectedConnections;

    /// <summary>The connections waiting for a slot under <see cref="ZabbixListenerOptions.MaxConcurrentConnections"/>.</summary>
    public const string QueuedConnections = ZabbixTelemetryNames.Instruments.ListenerQueuedConnections;

    /// <summary>How long a TLS handshake took, in seconds; <see cref="SecurityTag"/>, and <c>error.type</c> on failure.</summary>
    public const string TlsHandshakeDuration = ZabbixTelemetryNames.Instruments.ListenerTlsHandshakeDuration;

    /// <summary>The TLS handshakes in progress now, tagged <see cref="SecurityTag"/>.</summary>
    public const string ActiveTlsHandshakes = ZabbixTelemetryNames.Instruments.ListenerActiveTlsHandshakes;

    /// <summary>Why a connection was refused: <c>peer_not_allowed</c>, <c>peer_limit</c>, <c>listener_full</c>, <c>tls_not_allowed</c>, <c>unencrypted_not_allowed</c>, <c>connection_refused</c>.</summary>
    public const string RejectionTag = ZabbixTelemetryNames.Tags.ListenerRejection;

    /// <summary>How the served connection was protected: <c>unencrypted</c>, <c>psk</c> or <c>cert</c>.</summary>
    public const string SecurityTag = ZabbixTelemetryNames.Tags.TlsAccept;

    private static readonly ActivitySource s_listenerSource = new(Name, ScopeVersion(typeof(ZabbixListenerTelemetry).Assembly));

    /// <summary>
    /// The listener's meter scope, with the library's version: the trapper counts on the same meter, and a meter factory
    /// hands out one meter per name and version, so both create it from this.
    /// </summary>
    internal static MeterOptions Scope => new(Name) { Version = ScopeVersion(typeof(ZabbixListenerTelemetry).Assembly) };

    private readonly UpDownCounter<long> _active;
    private readonly Counter<long> _rejected;
    private readonly UpDownCounter<long> _queued;
    private readonly Histogram<double> _handshakeDuration;
    private readonly UpDownCounter<long> _handshakes;

    /// <summary>The listener's telemetry on the host's meters.</summary>
    /// <param name="meters">The host's meter factory; an owned meter when <see langword="null"/>.</param>
    /// <param name="time">The clock durations are measured on.</param>
    public ZabbixListenerTelemetry(IMeterFactory? meters = null, TimeProvider? time = null)
        : base(s_listenerSource, Name, ConnectionDuration, "How long a connection to a Zabbix listener lived, accept to close.", meters, time)
    {
        _active = Meter.CreateUpDownCounter<long>(ActiveConnections, unit: "{connection}", description: "Connections a Zabbix listener is serving now.");
        _rejected = Meter.CreateCounter<long>(RejectedConnections, unit: "{connection}", description: "Connections a Zabbix listener refused before serving them.");
        _queued = Meter.CreateUpDownCounter<long>(QueuedConnections, unit: "{connection}", description: "Connections a Zabbix listener has queued, waiting to start.");
        _handshakeDuration = Meter.CreateHistogram(TlsHandshakeDuration, unit: "s", description: "How long a TLS handshake on a Zabbix listener took.", tags: null, advice: DurationAdvice);
        _handshakes = Meter.CreateUpDownCounter<long>(ActiveTlsHandshakes, unit: "{handshake}", description: "TLS handshakes in progress on a Zabbix listener.");
    }

    /// <summary>
    /// The tags every connection instrument shares, Kestrel's: the transport, the network (<c>network.type</c>), and the
    /// local address and port. A dual-stack socket (<c>ListenAnyIP</c>'s <c>[::]</c>) takes an IPv4 peer on an IPv4-mapped
    /// address, which is counted as <c>ipv4</c>: the peer came over IPv4, and the address alone no longer says so.
    /// </summary>
    /// <param name="local">The connection's local endpoint, or where the listener is bound.</param>
    internal static TagList Endpoint(EndPoint? local)
    {
        var tags = new TagList { { "network.transport", "tcp" } };
        if (local is IPEndPoint server)
        {
            bool ipv4 = server.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork || server.Address.IsIPv4MappedToIPv6;
            tags.Add("network.type", ipv4 ? "ipv4" : "ipv6");
            tags.Add("server.address", server.Address.ToString());
            tags.Add("server.port", server.Port);
        }
        return tags;
    }

    /// <summary>
    /// <c>tls.protocol.version</c>'s value for a negotiated protocol: the numeric part of its name (<c>1.2</c>, <c>1.3</c>),
    /// as the conventions and Kestrel write it; <see langword="null"/> for one with no TLS version.
    /// </summary>
    /// <param name="protocol">The negotiated protocol.</param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5398:Avoid hardcoded SslProtocols values", Justification = "It names a protocol the handshake already negotiated, for a tag; it chooses none.")]
    internal static string? TlsProtocolVersion(System.Security.Authentication.SslProtocols protocol) => protocol switch
    {
        System.Security.Authentication.SslProtocols.Tls13 => "1.3",
        System.Security.Authentication.SslProtocols.Tls12 => "1.2",
        _ => null,
    };

    /// <summary>Counts a connection that waits for a slot, until <see cref="Dequeued"/>.</summary>
    /// <param name="endpoint">What <see cref="Endpoint"/> returned.</param>
    internal void Queued(in TagList endpoint) => _queued.Add(1, endpoint);

    /// <summary>Counts a queued connection out: it has a slot, or it gave up waiting.</summary>
    /// <param name="endpoint">The tags <see cref="Queued"/> was given.</param>
    internal void Dequeued(in TagList endpoint) => _queued.Add(-1, endpoint);

    /// <summary>Opens a TLS handshake: one more in progress, and its start time.</summary>
    /// <param name="endpoint">What <see cref="Endpoint"/> returned.</param>
    /// <param name="kind">The kind of handshake the hello asked for.</param>
    /// <param name="started">When the handshake began: the first byte of the hello was read.</param>
    internal Handshake HandshakeStarted(TagList endpoint, ZabbixTlsAcceptModes kind, long started)
    {
        endpoint.Add(SecurityTag, Word(kind));
        _handshakes.Add(1, endpoint);
        return new Handshake(endpoint, started);
    }

    /// <summary>
    /// Closes a TLS handshake: its duration, with <c>error.type</c> when it failed and <c>tls.protocol.version</c> when it
    /// negotiated one, and one fewer in progress.
    /// </summary>
    /// <param name="handshake">What <see cref="HandshakeStarted"/> returned.</param>
    /// <param name="failure">The failure, when it failed.</param>
    /// <param name="tlsProtocolVersion">The negotiated version, when known.</param>
    internal void HandshakeEnded(in Handshake handshake, Exception? failure, string? tlsProtocolVersion)
    {
        _handshakes.Add(-1, handshake.Tags);
        TagList tags = handshake.Tags;
        if (tlsProtocolVersion is not null) tags.Add("tls.protocol.version", tlsProtocolVersion);
        // Kestrel tags any exception, a cancelled handshake included: a handshake cut at the deadline didn't complete.
        if (failure is not null) tags.Add("error.type", ZabbixErrorType.Of(failure));
        _handshakeDuration.Record(Time.GetElapsedTime(handshake.StartTimestamp).TotalSeconds, tags);
    }

    /// <summary>The clock's timestamp now, for <see cref="HandshakeStarted"/>.</summary>
    internal long Timestamp() => Time.GetTimestamp();

    /// <summary>Opens a served connection: its server span, its start time, and one more active connection.</summary>
    /// <param name="local">Where the listener is bound.</param>
    /// <param name="peer">Who connected.</param>
    internal ZabbixOperation Accepted(EndPoint? local, EndPoint? peer)
    {
        TagList tags = Endpoint(local);
        _active.Add(1, tags);
        ZabbixOperation operation = Start(RequestSpan, ActivityKind.Server, tags);
        if (operation.Activity is { } activity && peer is IPEndPoint client)
        {
            activity.SetTag("client.address", client.Address.ToString());                        // span only: a metric tag per peer is unbounded
            activity.SetTag("client.port", client.Port);
        }
        return operation;
    }

    /// <summary>Closes a served connection: the span and the duration sample together, and one fewer active connection.</summary>
    /// <param name="operation">What <see cref="Accepted"/> returned.</param>
    /// <param name="security">How the connection was protected, once known.</param>
    /// <param name="tlsProtocolVersion">The TLS version a certificate handshake negotiated, when known.</param>
    /// <param name="failure">The failure, when it failed.</param>
    /// <param name="errorType">An explicit <c>error.type</c> (a timeout, a refusal inside the connection).</param>
    internal void Closed(in ZabbixOperation operation, ZabbixTlsAcceptModes? security, string? tlsProtocolVersion, Exception? failure = null, string? errorType = null)
    {
        _active.Add(-1, operation.Tags);
        TagList extra = security is { } kind ? new TagList { { SecurityTag, Word(kind) } } : default;
        if (tlsProtocolVersion is not null) extra.Add("tls.protocol.version", tlsProtocolVersion);
        Finish(operation, failure, errorType, extra);
    }

    /// <summary>
    /// Counts a connection refused before it was served, with the local endpoint's tags beside the reason, as Kestrel's
    /// <c>kestrel.rejected_connections</c> carries them.
    /// </summary>
    /// <param name="endpoint">What <see cref="Endpoint"/> returned for the connection's local endpoint.</param>
    /// <param name="reason">The <see cref="RejectionTag"/> value.</param>
    internal void Rejected(TagList endpoint, string reason)
    {
        endpoint.Add(RejectionTag, reason);
        _rejected.Add(1, endpoint);
    }

    /// <summary>Zabbix's own word for a connection kind (<c>TLSAccept</c>'s vocabulary).</summary>
    /// <param name="kind">One kind.</param>
    internal static string Word(ZabbixTlsAcceptModes kind) => kind switch
    {
        ZabbixTlsAcceptModes.Psk => "psk",
        ZabbixTlsAcceptModes.Certificate => "cert",
        _ => "unencrypted",
    };

    /// <summary>A TLS handshake in progress: its tags and its start.</summary>
    /// <param name="Tags">The endpoint's tags and the handshake's kind.</param>
    /// <param name="StartTimestamp">When it began, on the listener's clock.</param>
    internal readonly record struct Handshake(TagList Tags, long StartTimestamp);
}
