// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Community.Zabbix.Hosting;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Polly;

namespace Community.Zabbix;

/// <summary>
/// Speaks the Zabbix protocol, the framed messages Zabbix's own components exchange over TCP: it sends values to a server or
/// proxy as <c>zabbix_sender</c> does, asks a server for its status and queue as the web frontend does, and reads an item
/// from an agent as <c>zabbix_get</c> does. For the JSON-RPC API, the frontend's hosts, items and history, see
/// <c>ZabbixClient</c>.
/// </summary>
/// <remarks>
/// <para>
/// The client belongs to one server or proxy, <see cref="ZabbixWireClientOptions.Server"/>, and a read from an agent names the
/// agent, so the same client reads from many. Each request connects, sends one message, reads the reply and closes; methods
/// are safe to call at the same time.
/// </para>
/// <para>
/// A server is enough for the constructor. <see cref="CreateBuilder"/> builds a client with more to set, and
/// <see cref="ZabbixWireClientServiceCollectionExtensions.AddZabbixWireClient(Microsoft.Extensions.DependencyInjection.IServiceCollection, string)"/>
/// registers one in an application's container, with the same verbs.
/// </para>
/// <para>
/// A client's settings are fixed when it's built: the constructors copy the options they're given, so a later change to
/// that object doesn't reach the client. The options are checked at the first request, which is where certificate mode's
/// files are read. Options that can't be used, a certificate file that can't be read among them, throw
/// <see cref="InvalidOperationException"/> there, with the cause inside, as does a request to the server when none is set,
/// or when the token would cross the network in clear (<see cref="ZabbixWireClientOptions.AllowUnencryptedCredentials"/>).
/// </para>
/// <para>
/// Every call runs through the client's resilience pipeline, its <see cref="ZabbixWireClientOptions.Resilience"/>'s
/// <see cref="ZabbixResilienceOptions.Request"/>: up to three retries, with exponential backoff and jitter, within 30 seconds.
/// A request no node received is sent again, and so is a read; a write the server may have received, such as a frame of
/// <c>sender data</c>, never is, so a call that fails can take up to 30 seconds to say so. A client from a container uses
/// the pipeline the container registered for it, which reloads with its options; one you construct builds its own.
/// </para>
/// <para>
/// A client from a container, injected or returned by <see cref="IZabbixWireClientFactory"/>, is shared: the container owns
/// it and disposes it when it's disposed, and a caller's <see cref="Dispose()"/> or <see cref="DisposeAsync"/> leaves it
/// running, as disposing an <c>HttpClient</c> from <c>IHttpClientFactory</c> leaves its handler. A client you construct, or
/// build with <see cref="CreateBuilder"/>, is yours to dispose.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using var wire = new ZabbixWireClient("zbx-server-01");
/// await wire.SendAsync("web-01", pending, 42);
/// ZabbixAgentAnswer uname = await wire.GetAgentItemAsync("web-01", "system.uname");
/// </code>
/// </example>
public class ZabbixWireClient : IDisposable, IAsyncDisposable
{
    /// <summary>The port an agent listens on unless its address names another.</summary>
    public const int DefaultAgentPort = ZabbixGetter.DefaultPort;

    /// <summary>The trapper port of a server or proxy.</summary>
    public const int DefaultServerPort = ZabbixServerNode.DefaultPort;

    /// <summary>How many agents a client keeps what it learned about (that one speaks plaintext); past that it forgets them all.</summary>
    internal const int MaxAgents = 1024;

    private readonly ZabbixExchangeCallback? _exchange;
    private readonly ILoggerFactory _loggers;
    private readonly TimeProvider _time;
    private readonly ZabbixWireTelemetry? _telemetry;                    // on the application's meters, when it gave them
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ZabbixGetter> _getters = new(StringComparer.OrdinalIgnoreCase);   // by the agent's node, host names in any case
    private (ZabbixSender Sender, ZabbixServerWire ServerWire)? _connected;
    private ZabbixNodeLink? _serverLink;
    private ZabbixCertificateTrust? _trust;                              // certificate mode's files, read once for every link
    private ZabbixPipelines? _pipelines;                                 // the container's, or the client's own once built
    private bool _ownsPipelines;
    private IDisposable? _container;
    private bool _checked;
    private bool _disposed;
    private bool _shared;                                                // the container's: a caller's dispose leaves it running
    private bool _released;                                              // the container's owner let it go

    /// <summary>A client with the default options, which reads from agents: it has no server to send to.</summary>
    public ZabbixWireClient()
        : this(new ZabbixWireClientOptions())
    {
    }

    /// <summary>A client of <paramref name="server"/>.</summary>
    /// <param name="server">The server or proxy: <c>host</c> or <c>host:port</c> (port 10051 when omitted, and an IPv6 address with a port is bracketed), or the nodes of one HA cluster, <c>zbx1;zbx2</c>.</param>
    /// <exception cref="ArgumentException"><paramref name="server"/> is empty, or does not name a server or proxy.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="server"/> is <see langword="null"/>.</exception>
    public ZabbixWireClient(string server)
        : this(ForServer(server))
    {
    }

    /// <summary>A client of the server or proxy at <paramref name="nodes"/>: one node, or the nodes of one HA cluster, tried in order.</summary>
    /// <param name="nodes">The server's nodes, in failover order: their host names or IP addresses, and their ports.</param>
    /// <exception cref="ArgumentException">No node, a node named twice, or a node on port 0.</exception>
    /// <example>
    /// <code language="csharp">
    /// using var wire = new ZabbixWireClient(
    ///     new DnsEndPoint("zbx-1", 10051),
    ///     new DnsEndPoint("zbx-2", 10051));
    /// </code>
    /// </example>
    public ZabbixWireClient(params ReadOnlySpan<DnsEndPoint> nodes)
        : this(new ZabbixWireClientOptions { Server = ZabbixServerActiveText.Destination(nodes, nameof(nodes)) })
    {
    }

    /// <summary>
    /// A client of the server or proxy at <paramref name="nodes"/>, as <c>ZabbixWireClient(params ReadOnlySpan&lt;DnsEndPoint&gt;)</c>
    /// is: each node a <see cref="DnsEndPoint"/> or an <see cref="IPEndPoint"/>, such as a listener's <c>LocalEndPoints[0]</c>.
    /// </summary>
    /// <param name="nodes">The nodes, in failover order: each a <see cref="DnsEndPoint"/> or an <see cref="IPEndPoint"/>.</param>
    /// <exception cref="ArgumentException">No node, a node that is neither a <see cref="DnsEndPoint"/> nor an <see cref="IPEndPoint"/>, a node named twice, or a node on port 0.</exception>
    public ZabbixWireClient(params ReadOnlySpan<EndPoint> nodes)
        : this(new ZabbixWireClientOptions { Server = ZabbixServerActiveText.Destination(nodes, nameof(nodes)) })
    {
    }

    /// <summary>A client as <paramref name="options"/> says.</summary>
    /// <param name="options">The client's options, copied: a later change to them doesn't reach the client.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ZabbixWireClient(ZabbixWireClientOptions options)
        : this(options, null, null, null)
    {
    }

    /// <summary>A client as <paramref name="options"/> says, with the application's logging, clock and meters.</summary>
    /// <param name="options">The client's options, copied: a later change to them doesn't reach the client.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock the deadlines run on; the system's when <see langword="null"/>.</param>
    /// <param name="meters">
    /// The application's meter factory, which the client's metrics are created on; the wire's own meter when
    /// <see langword="null"/>. The caller keeps owning it.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ZabbixWireClient(ZabbixWireClientOptions options, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options.Clone();
        _loggers = loggers ?? NullLoggerFactory.Instance;
        _time = time ?? TimeProvider.System;
        _telemetry = meters is null ? null : new ZabbixWireTelemetry(meters, _time);
    }

    // A registration's: the pipelines the container registered under the client's name, which reload with its options.
    internal ZabbixWireClient(ZabbixWireClientOptions options, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters, ZabbixPipelines pipelines)
        : this(options, loggers, time, meters)
    {
        _pipelines = pipelines;
    }

    /// <summary>
    /// A client whose every request goes over <paramref name="exchange"/>, as an <c>HttpClient</c> sends through a handler:
    /// a <see cref="ZabbixWireLink"/>'s exchange, one that decorates it, or one that stands in for it in a test.
    /// </summary>
    /// <param name="exchange">The transport. It decides where a request goes, and the caller keeps owning it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="exchange"/> is <see langword="null"/>.</exception>
    public ZabbixWireClient(ZabbixExchangeCallback exchange)
        : this(exchange, new ZabbixWireClientOptions(), null, null, null)
    {
    }

    /// <summary>A client whose every request goes over <paramref name="exchange"/>, with the application's options, logging, clock and meters.</summary>
    /// <param name="exchange">The transport. It decides where a request goes, and the caller keeps owning it.</param>
    /// <param name="options">The client's options, copied. <see cref="ZabbixWireClientOptions.Connection"/> doesn't apply, because the transport has its own, and <see cref="ZabbixWireClientOptions.Server"/> only names the other end in logs and failures.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock the deadlines run on; the system's when <see langword="null"/>.</param>
    /// <param name="meters">
    /// The application's meter factory, which the client's metrics are created on; the wire's own meter when
    /// <see langword="null"/>. The caller keeps owning it.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="exchange"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
    public ZabbixWireClient(ZabbixExchangeCallback exchange, ZabbixWireClientOptions options, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(options, loggers, time, meters)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        _exchange = exchange;
    }

    /// <summary>The client's own copy of its options, fixed when it was built.</summary>
    internal ZabbixWireClientOptions Options { get; }

    /// <summary>
    /// Starts a builder for a client with more than a server to set: more nodes, TLS, a token, deadlines, or logging.
    /// </summary>
    /// <returns>A builder whose <see cref="ZabbixWireClientBuilder.Build"/> returns the client.</returns>
    /// <example>
    /// <code language="csharp">
    /// using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    ///     .WithServer("zbx-server-01")
    ///     .WithToken(token)
    ///     .WithTimeout(TimeSpan.FromSeconds(5))
    ///     .Build();
    /// </code>
    /// </example>
    public static ZabbixWireClientBuilder CreateBuilder() => new();

    /// <summary>What sends values, for the send loop in <c>Community.Zabbix.Agent</c>.</summary>
    internal ZabbixSender Sender => Connect().Sender;

    /// <summary>The connections the client holds: the server's, and one for each agent it remembers.</summary>
    internal IReadOnlyList<ZabbixNodeLink> Links
    {
        get
        {
            lock (_gate)
            {
                IEnumerable<ZabbixNodeLink?> links = [_serverLink, .. _getters.Values.Select(getter => getter.Link)];
                return [.. links.OfType<ZabbixNodeLink>()];
            }
        }
    }

    private ZabbixServerWire ServerWire => Connect().ServerWire;

    /// <summary>
    /// Sends values and returns the server's answer. The values go in frames of at most <see cref="ZabbixWireClientOptions.BatchSize"/> values
    /// and <see cref="ZabbixWireClientOptions.MaxBatchBytes"/> bytes, in order, each sent when the one before was answered, as
    /// <c>zabbix_sender</c> sends its batches. A returned answer is a success: every frame was taken, and
    /// <see cref="ZabbixSenderResponse.Failed"/> counts the values the server refused inside them.
    /// </summary>
    /// <remarks>
    /// When the first frame fails, nothing was taken, and the failure is thrown as it is (the exceptions below). When a
    /// later frame fails, the frames before it were taken and sending stops there, as <c>zabbix_sender</c> stops at a
    /// failed batch: the failure is a <see cref="ZabbixSenderIncompleteException"/> that carries the answer for the frames
    /// taken and the values the server did not confirm, so a caller sends those again and nothing twice. A cancellation of
    /// <paramref name="cancellationToken"/> after the first frame was taken is a <see cref="ZabbixSenderCanceledException"/>
    /// carrying the same.
    /// </remarks>
    /// <param name="values">The values to send, each with its host, key, value and clock.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The trapper's counted answer, summed over the frames the values took.</returns>
    /// <exception cref="ArgumentException">One item alone is larger than <see cref="ZabbixWireClientOptions.MaxBatchBytes"/> allows; nothing was sent.</exception>
    /// <exception cref="System.Net.Sockets.SocketException">No node could be reached.</exception>
    /// <exception cref="IOException">The connection was lost mid-exchange (a standby HA node resets it), or a proxy group
    /// redirected the values and the redirect could not be followed (nothing was taken).</exception>
    /// <exception cref="System.Security.Authentication.AuthenticationException">The TLS handshake was refused.</exception>
    /// <exception cref="TimeoutException">The deadline passed.</exception>
    /// <exception cref="InvalidDataException">The reply was not a frame, or not JSON.</exception>
    /// <exception cref="ZabbixTrapperRefusedException">The trapper answered with something other than a counted success.</exception>
    /// <exception cref="ZabbixSenderIncompleteException">A frame failed after earlier frames of the call were taken.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    /// <exception cref="ZabbixSenderCanceledException">The token was cancelled after earlier frames of the call were taken.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled before the first frame was taken.</exception>
    /// <exception cref="InvalidOperationException"><see cref="ZabbixWireClientOptions.Server"/> is not set, or does not parse, or the token would go unencrypted to another host (<see cref="ZabbixWireClientOptions.AllowUnencryptedCredentials"/>).</exception>
    public virtual Task<ZabbixSenderResponse> SendAsync(IReadOnlyCollection<ZabbixValue> values, CancellationToken cancellationToken = default) => Sender.SendAsync(values, cancellationToken);

    /// <summary>
    /// Sends values as <see cref="SendAsync(IReadOnlyCollection{ZabbixValue}, CancellationToken)"/> does, and reports the
    /// answers so far each time the server answers a frame: for a long send, how many of the values are taken.
    /// </summary>
    /// <param name="values">The values to send, each with its host, key, value and clock.</param>
    /// <param name="progress">
    /// Receives the sum of the answers so far after each frame, the last one included; <see cref="ZabbixSenderResponse.Total"/>
    /// of <paramref name="values"/>' count is done. The next frame waits for <see cref="IProgress{T}.Report"/> to return, and an
    /// exception it throws ends the send; <see cref="Progress{T}"/> returns at once.
    /// </param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The trapper's counted answer, summed over the frames the values took.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> or <paramref name="progress"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixSenderIncompleteException">A frame failed after earlier frames of the call were taken.</exception>
    /// <exception cref="ZabbixSenderCanceledException">The token was cancelled after earlier frames of the call were taken.</exception>
    /// <remarks>It fails as the overload without <paramref name="progress"/> does, with the exceptions listed there.</remarks>
    public virtual Task<ZabbixSenderResponse> SendAsync(IReadOnlyCollection<ZabbixValue> values, IProgress<ZabbixSenderResponse> progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return Sender.SendAsync(values, progress, cancellationToken);
    }

    /// <summary>Sends one value of a typed item to the server or proxy, collected now.</summary>
    /// <typeparam name="T">The item's value type.</typeparam>
    /// <param name="hostName">The technical name of the host the value belongs to.</param>
    /// <param name="key">The typed key of the item the value belongs to.</param>
    /// <param name="value">The value to send.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The trapper's counted answer.</returns>
    public virtual Task<ZabbixSenderResponse> SendAsync<T>(string hostName, ZabbixItemKey<T> key, T value, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
        => SendAsync([ZabbixValue.From(hostName, key, value, _time.GetUtcNow())], cancellationToken);

    /// <summary>Sends several values together, in the frames <see cref="ZabbixWireClientOptions.BatchSize"/> allows.</summary>
    /// <param name="build">What adds the values to the batch.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The trapper's counted answer, summed over the frames.</returns>
    public virtual Task<ZabbixSenderResponse> SendAsync(Action<ZabbixSendBatch> build, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(build);
        var batch = new ZabbixSendBatch(_time);
        build(batch);
        return SendAsync(batch.Values, cancellationToken);
    }

    /// <summary>Reads a typed item from an agent, as <c>zabbix_get</c> does.</summary>
    /// <typeparam name="T">The item's value type.</typeparam>
    /// <param name="agent">The agent: <c>host</c> or <c>host:port</c> (port <see cref="DefaultAgentPort"/> when omitted).</param>
    /// <param name="key">The typed key of the item to read.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ZabbixItemNotSupportedException">The agent doesn't support the item.</exception>
    /// <exception cref="FormatException">The value isn't a <typeparamref name="T"/>.</exception>
    public virtual async Task<T> GetAgentItemAsync<T>(string agent, ZabbixItemKey<T> key, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
        => Typed(key, await GetAgentItemAsync(agent, key.Key, cancellationToken).ConfigureAwait(false));

    /// <summary>Reads a typed item from an agent, as <c>zabbix_get</c> does.</summary>
    /// <typeparam name="T">The item's value type.</typeparam>
    /// <param name="agent">The agent's host and port.</param>
    /// <param name="key">The typed key of the item to read.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ZabbixItemNotSupportedException">The agent doesn't support the item.</exception>
    /// <exception cref="FormatException">The value isn't a <typeparamref name="T"/>.</exception>
    public virtual async Task<T> GetAgentItemAsync<T>(DnsEndPoint agent, ZabbixItemKey<T> key, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
        => Typed(key, await GetAgentItemAsync(agent, key.Key, cancellationToken).ConfigureAwait(false));

    /// <summary>Reads an item from an agent, as <c>zabbix_get</c> does.</summary>
    /// <param name="agent">The agent: <c>host</c> or <c>host:port</c> (port <see cref="DefaultAgentPort"/> when omitted).</param>
    /// <param name="key">The item key, with its parameters: <c>vfs.fs.size[/,pfree]</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value, or why the agent does not support the key.</returns>
    /// <inheritdoc cref="GetAgentItemAsync(string, ZabbixItemKey, CancellationToken)" path="/exception"/>
    public Task<ZabbixAgentAnswer> GetAgentItemAsync(string agent, string key, CancellationToken cancellationToken = default) => GetAgentItemAsync(agent, ZabbixItemKey.Parse(key), cancellationToken);

    /// <summary>Reads an item from an agent, as <c>zabbix_get</c> does.</summary>
    /// <param name="agent">The agent: <c>host</c> or <c>host:port</c> (port <see cref="DefaultAgentPort"/> when omitted).</param>
    /// <param name="key">The item key, with its parameters.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value, or why the agent does not support the key.</returns>
    /// <exception cref="ArgumentException"><paramref name="agent"/> is empty, or does not parse.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="agent"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixAgentRefusedException">The agent refused the request.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public virtual Task<ZabbixAgentAnswer> GetAgentItemAsync(string agent, ZabbixItemKey key, CancellationToken cancellationToken = default) => Getter(agent).GetAsync(key, cancellationToken);

    /// <summary>Reads an item from an agent, as <c>zabbix_get</c> does.</summary>
    /// <param name="agent">The agent's host and port.</param>
    /// <param name="key">The item key, with its parameters.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value, or why the agent does not support the key.</returns>
    /// <exception cref="ArgumentException"><paramref name="agent"/> has no host name or address, or its port is 0.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="agent"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixAgentRefusedException">The agent refused the request.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public virtual Task<ZabbixAgentAnswer> GetAgentItemAsync(DnsEndPoint agent, ZabbixItemKey key, CancellationToken cancellationToken = default) => Getter(Node(agent)).GetAsync(key, cancellationToken);

    /// <summary>Reads an item from an agent, as <c>zabbix_get</c> does.</summary>
    /// <param name="agent">The agent's host and port.</param>
    /// <param name="key">The item key, with its parameters: <c>vfs.fs.size[/,pfree]</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value, or why the agent does not support the key.</returns>
    /// <exception cref="FormatException"><paramref name="key"/> isn't an item key.</exception>
    /// <inheritdoc cref="GetAgentItemAsync(DnsEndPoint, ZabbixItemKey, CancellationToken)" path="/exception"/>
    public Task<ZabbixAgentAnswer> GetAgentItemAsync(DnsEndPoint agent, string key, CancellationToken cancellationToken = default) => GetAgentItemAsync(agent, ZabbixItemKey.Parse(key), cancellationToken);

    // A typed read's value, or why the agent doesn't support the key.
    private static T Typed<T>(ZabbixItemKey<T> key, ZabbixAgentAnswer answer)
        where T : ISpanParsable<T>
        => answer is { IsSupported: true, Value: { } value } ? key.ParseValue(value) : throw ZabbixItemNotSupportedException.ForKey(key.Key, answer.Error);

    /// <summary>
    /// The server's queue of overdue items as a query: <c>Queue.Where(q =&gt; q.Delay &gt;= TimeSpan.FromMinutes(5)).CountAsync()</c>,
    /// <c>Queue.Take(20).ToListAsync()</c>, <c>Queue.CountByAsync(q =&gt; q.Proxy)</c>. It runs through this client's queue
    /// methods, so a client a test substitutes answers it too.
    /// </summary>
    public virtual ZabbixQueue Queue => new(this);

    /// <summary>
    /// <c>zabbix.stats</c>: the internal statistics of the server or proxy, the values of its <c>zabbix[...]</c> items
    /// (<c>StatsAllowedIP</c> must admit this address).
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The statistics; what differs between a server and a proxy, or between versions, is in its <see cref="IZabbixAdditionalFields.AdditionalFields"/>.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused (<c>Permission denied.</c> when the address is not allowed).</exception>
    /// <exception cref="InvalidDataException">The reply isn't the statistics' shape.</exception>
    public virtual Task<ZabbixServerStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default) => ServerWire.GetStatisticsAsync(cancellationToken);

    /// <summary><c>zabbix.stats</c> with <c>type: queue</c>: how many items are overdue by at least 6 s, the server's default.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The count.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused.</exception>
    public Task<long> GetQueueSizeAsync(CancellationToken cancellationToken = default) => GetQueueSizeAsync(null, null, cancellationToken);

    /// <summary><c>zabbix.stats</c> with <c>type: queue</c>: how many items are overdue by at least <paramref name="fromDelay"/>.</summary>
    /// <param name="fromDelay">The least delay counted.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The count.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused.</exception>
    public Task<long> GetQueueSizeAsync(TimeSpan fromDelay, CancellationToken cancellationToken = default) => GetQueueSizeAsync(fromDelay, null, cancellationToken);

    /// <summary>
    /// <c>zabbix.stats</c> with <c>type: queue</c>: how many items are overdue by at least <paramref name="fromDelay"/> and,
    /// when given, at most <paramref name="toDelay"/>.
    /// </summary>
    /// <param name="fromDelay">The least delay counted; 6 s, the server's default, when <see langword="null"/>.</param>
    /// <param name="toDelay">The most delay counted; unbounded when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The count.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused.</exception>
    public virtual Task<long> GetQueueSizeAsync(TimeSpan? fromDelay, TimeSpan? toDelay, CancellationToken cancellationToken = default) => ServerWire.GetQueueSizeAsync(fromDelay, toDelay, cancellationToken);

    /// <summary><c>queue.get</c> as an overview: overdue items counted by delay and grouped by item type (super admin only).</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>One row per item type with overdue items.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused (the session is not a super admin's).</exception>
    public Task<IReadOnlyList<ZabbixQueueDelays>> GetQueueAsync(CancellationToken cancellationToken = default) => GetQueueAsync(ZabbixQueueOverview.ByItemType, cancellationToken);

    /// <summary><c>queue.get</c> as an overview: overdue items counted by delay, grouped by item type or by proxy (super admin only).</summary>
    /// <param name="overview">How to group.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>One row per item type or proxy with overdue items.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused (the session is not a super admin's).</exception>
    public virtual Task<IReadOnlyList<ZabbixQueueDelays>> GetQueueAsync(ZabbixQueueOverview overview, CancellationToken cancellationToken = default) => ServerWire.GetQueueAsync(overview, cancellationToken);

    /// <summary><c>queue.get</c> in detail: the most overdue items, up to <paramref name="limit"/>, and the total (super admin only).</summary>
    /// <param name="limit">How many items to list.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The items and the total.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused.</exception>
    public virtual Task<ZabbixQueueDetails> GetQueueDetailsAsync(int limit, CancellationToken cancellationToken = default) => ServerWire.GetQueueDetailsAsync(limit, cancellationToken);

    /// <summary>
    /// <c>status.get</c> with <c>type: full</c>: the counts the frontend's System information page shows, for the whole
    /// installation and for each proxy.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The counts; every count is <see langword="null"/> for a session that isn't a super admin's.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused (the session is not valid).</exception>
    /// <exception cref="InvalidDataException">The reply isn't the counts' shape.</exception>
    public virtual Task<ZabbixServerStatus> GetStatusAsync(CancellationToken cancellationToken = default) => ServerWire.GetStatusAsync(cancellationToken);

    /// <summary><c>status.get</c> with <c>type: ping</c>: whether the server is running and takes this session (the frontend's <c>isRunning</c>).</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the server answered.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused (the session is not valid).</exception>
    public virtual Task PingAsync(CancellationToken cancellationToken = default) => ServerWire.PingAsync(cancellationToken);

    /// <summary><c>item.test</c>: the server runs one item's collection and preprocessing as the frontend's "Test" does.</summary>
    /// <param name="request">The item, its host, and how the preprocessing test runs.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value the server collected, or why it couldn't, and what the preprocessing steps made of it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixServerRefusedException">The server refused (the session is a user's, not an admin's).</exception>
    /// <exception cref="InvalidDataException">The reply isn't a test's shape.</exception>
    public virtual Task<ZabbixItemTestResult> TestItemAsync(ZabbixItemTestRequest request, CancellationToken cancellationToken = default) => CredentialWire.TestItemAsync(request, cancellationToken);

    /// <summary><c>alert.send</c>: a test message through a media type that takes no parameters, as the frontend's "Test" sends it.</summary>
    /// <param name="mediaTypeId">The media type.</param>
    /// <param name="sendTo">Who receives the message, as the media type addresses them.</param>
    /// <param name="subject">The subject of the test message.</param>
    /// <param name="message">The body of the test message.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What a webhook returned and logged; empty for the other media types.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused, or the message didn't go out (the media type's error).</exception>
    public Task<ZabbixAlertSendResult> SendAlertAsync(ZabbixMediaTypeId mediaTypeId, string sendTo, string subject, string message, CancellationToken cancellationToken = default)
        => SendAlertAsync(mediaTypeId, sendTo, subject, message, null, cancellationToken);

    /// <summary>
    /// <c>alert.send</c>: a test message through a media type, as the frontend's "Test" sends it
    /// (<c>CControllerMediatypeTestSend</c>): a script media type's parameters as a list of values, a webhook's as an object
    /// of name to value (the server reads <c>parameters</c> as the brackets they are, <c>trapper_process_alert_send</c>).
    /// </summary>
    /// <param name="mediaTypeId">The media type.</param>
    /// <param name="sendTo">Who receives the message, as the media type addresses them.</param>
    /// <param name="subject">The subject of the test message.</param>
    /// <param name="message">The body of the test message.</param>
    /// <param name="parameters">A script's or a webhook's parameters; none for the other types.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What a webhook returned and logged; empty for the other media types.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused, or the message didn't go out (the media type's error).</exception>
    public virtual Task<ZabbixAlertSendResult> SendAlertAsync(ZabbixMediaTypeId mediaTypeId, string sendTo, string subject, string message, ZabbixAlertParameters? parameters, CancellationToken cancellationToken = default) => CredentialWire.SendAlertAsync(mediaTypeId, sendTo, subject, message, parameters, cancellationToken);

    /// <summary><c>report.test</c>: a scheduled report generated now and sent to the session's user.</summary>
    /// <param name="request">The report: its dashboard, the user whose view it shows, its period, and its message.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Whether the report reached each recipient.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixServerRefusedException">The server refused (the report manager is off, or the report couldn't be generated).</exception>
    /// <exception cref="InvalidDataException">The reply isn't a test's shape.</exception>
    public virtual Task<ZabbixReportTestResult> TestReportAsync(ZabbixReportTestRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ServerWire.TestReportAsync(request.Now is null ? request with { Now = _time.GetUtcNow() } : request, cancellationToken);
    }

    /// <summary><c>expressions.evaluate</c>: trigger expressions evaluated by the server.</summary>
    /// <param name="expressions">The trigger expressions to evaluate.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>One result per expression.</returns>
    /// <exception cref="ZabbixServerRefusedException">The server refused.</exception>
    public virtual Task<IReadOnlyList<ZabbixExpressionResult>> EvaluateExpressionsAsync(IEnumerable<string> expressions, CancellationToken cancellationToken = default) => ServerWire.EvaluateExpressionsAsync(expressions, cancellationToken);

    /// <summary>
    /// Sends a request the client has no method for, with the session id: the low-level path for a handler that reads a
    /// <c>data</c> object, in the server's own form, and whose reply the caller reads itself.
    /// </summary>
    /// <param name="request">The request name.</param>
    /// <param name="data">The request's <c>data</c> object.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The reply as the server sent it.</returns>
    /// <exception cref="ArgumentException"><paramref name="request"/> is empty.</exception>
    /// <exception cref="ZabbixServerRefusedException">The server refused.</exception>
    public virtual Task<ZabbixServerReply> SendRequestAsync(string request, JsonElement data, CancellationToken cancellationToken = default) => ServerWire.SendRequestAsync(request, data, cancellationToken);

    /// <summary>
    /// Releases what the client built: its connections, what certificate mode read from their files, and the container a
    /// <see cref="ZabbixWireClientBuilder"/> built it in. A given exchange stays the caller's. A shared client, one a
    /// container handed out, is left running: the container disposes it.
    /// </summary>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases what the client built, as <see cref="Dispose()"/> does. A shared client, one a container handed out, is left
    /// running: the container disposes it.
    /// </summary>
    /// <returns>A task that completes when the client is released.</returns>
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore().ConfigureAwait(false);
        Dispose(disposing: false);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases what the client holds, as <see cref="Dispose(bool)"/> does: nothing it holds needs to be awaited. A shared
    /// client is released only by its container.
    /// </summary>
    /// <returns>A task that completes when the client is released.</returns>
    protected virtual ValueTask DisposeAsyncCore()
    {
        ReleaseHeld();
        return ValueTask.CompletedTask;
    }

    /// <summary>Releases what the client holds; see <see cref="Dispose()"/>. A shared client is released only by its container.</summary>
    /// <param name="disposing">Whether this is <see cref="Dispose()"/>, rather than the end of <see cref="DisposeAsync"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing) ReleaseHeld();
    }

    // The connections, the getters, the trust and the builder's container, once, and not while a container shares the client.
    private void ReleaseHeld()
    {
        IDisposable? container;
        lock (_gate)
        {
            if (_disposed || (_shared && !_released)) return;
            _disposed = true;
            if (_connected is { } connected)
            {
                connected.Sender.Dispose();
                connected.ServerWire.Dispose();
            }
            _serverLink?.Dispose();
            foreach (ZabbixGetter getter in _getters.Values) getter.Dispose();
            if (_ownsPipelines) _pipelines?.Dispose();
            _telemetry?.Dispose();
            _trust?.Dispose();
            (container, _container) = (_container, null);
        }

        // Outside the gate: the container disposes this client too, since it built it, and that call returns at once.
        container?.Dispose();
    }

    /// <summary>Whether a container shares the client: it owns it, and a caller's dispose leaves it running.</summary>
    internal bool IsShared
    {
        get { lock (_gate) return _shared; }
    }

    /// <summary>Makes the client the container's, which <see cref="ZabbixWireClientOwner"/> releases when the container is disposed.</summary>
    /// <returns>This client.</returns>
    internal ZabbixWireClient Share()
    {
        lock (_gate) _shared = true;
        return this;
    }

    /// <summary>Releases the client, shared or not: the container's disposal, through <see cref="ZabbixWireClientOwner"/>.</summary>
    internal void Release()
    {
        lock (_gate) _released = true;
        Dispose();
    }

    /// <summary>
    /// Gives the client the container a <see cref="ZabbixWireClientBuilder"/> built it in, to dispose with itself. The client
    /// is the caller's from then on, not shared.
    /// </summary>
    /// <param name="container">The builder's container, which built this client.</param>
    internal void OwnContainer(IDisposable container)
    {
        lock (_gate)
        {
            _container = container;
            _shared = false;
        }
    }

    private static ZabbixWireClientOptions ForServer(string server)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        if (!ZabbixWireClientOptions.TryParseServer(server, out _, out string? reason)) throw new ArgumentException(reason, nameof(server));
        return new ZabbixWireClientOptions { Server = server };
    }

    // The options are read here, at the first request: what is wrong by then is the client's state, not an argument.
    private void CheckOptions()
    {
        if (_checked) return;
        ZabbixOptionsCheck.RequireValid(nameof(ZabbixWireClient), Options, new ZabbixWireClientOptionsValidator());
        _checked = true;
    }

    private IReadOnlyList<ZabbixServerNode> ServerNodes()
    {
        if (string.IsNullOrWhiteSpace(Options.Server))
            throw new InvalidOperationException("This request goes to a server or proxy, and none is set. You must give the client one: pass it to the constructor, or set it with WithServer.");
        return ZabbixWireClientOptions.TryParseServer(Options.Server, out IReadOnlyList<ZabbixServerNode>? nodes, out string? reason) ? nodes : throw new InvalidOperationException(reason);
    }

    // The token never crosses the network in clear unless the options allow it (AllowUnencryptedCredentials). Checked where
    // the client builds its own link, before anything is written, and against every node, since a failover can reach any of
    // them; a given exchange decides how it connects, so its requests aren't checked.
    private void RequireTokenProtected(IReadOnlyList<ZabbixServerNode> nodes)
    {
        foreach (ZabbixServerNode node in nodes)
        {
            if (!Options.AllowsTokenTo(node))
                throw new InvalidOperationException($"The server {node} is another host and the connection to it is unencrypted, so the token would cross the network in clear; set TLS (WithPsk or WithCertificate), or set AllowUnencryptedCredentials.");
        }
    }

    // For the requests whose body can hold credentials of its own (an interface's SNMP secrets, a webhook's parameters): held
    // to the token's rule when there is no token, which Connect has checked when there is one.
    private ZabbixServerWire CredentialWire
    {
        get
        {
            ZabbixServerWire wire = ServerWire;
            if (_exchange is null && string.IsNullOrEmpty(Options.Token))
            {
                foreach (ZabbixServerNode node in ServerNodes())
                {
                    if (!Options.AllowsCredentialsTo(node))
                        throw new InvalidOperationException($"The server {node} is another host and the connection to it is unencrypted, so the credentials the request can hold would cross the network in clear; set TLS (WithPsk or WithCertificate), or set AllowUnencryptedCredentials.");
                }
            }
            return wire;
        }
    }

    // Thrown at the call, as a usage error is (TAP): a file the options name is what is wrong, not the request that read it.
    private static T Usable<T>(Func<T> build)
    {
        try
        {
            return build();
        }
        catch (Exception unusable) when (unusable is IOException or InvalidDataException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            throw new InvalidOperationException($"Options.Connection cannot be used: {unusable.Message}", unusable);
        }
    }

    // A connection on the client's trust: building one reads no file.
    private ZabbixNodeLink Open(IReadOnlyList<ZabbixServerNode> nodes, ILogger logger, ZabbixCertificateTrust? trust)
        => Usable(() => new ZabbixNodeLink(nodes, Options.Connection, _time, logger, _telemetry, trust));

    // Certificate mode's files, read once for the server's connection and every agent's, and outside the gate, so a call
    // that needs no file never waits on a disk. Two first calls may both read them: the client keeps one and releases the
    // other.
    private ZabbixCertificateTrust? Trust()
    {
        if (_exchange is not null || Options.Connection.Tls is not { Mode: ZabbixTlsConnectMode.Certificate } certificate) return null;
        lock (_gate)
        {
            if (_trust is not null) return _trust;
        }
        ZabbixCertificateTrust read = Usable(() =>
        {
            ZabbixTls.Validate(certificate);
            return ZabbixCertificateTrust.Load(certificate, _time);
        });
        ZabbixCertificateTrust? kept;
        lock (_gate) kept = _disposed ? null : _trust ??= read;
        if (kept != read) read.Dispose();
        ObjectDisposedException.ThrowIf(kept is null, this);
        return kept;
    }

    // Built once, at the first request that needs the server; the sends and the server's requests share its node list.
    // Sends follow a proxy group's redirects as zabbix_sender does; a server never sends one to the frontend's requests.
    private (ZabbixSender Sender, ZabbixServerWire ServerWire) Connect()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_connected is { } connected) return connected;
            CheckOptions();
            if (_exchange is null) RequireTokenProtected(ServerNodes());                // before a file is read
        }
        ZabbixCertificateTrust? trust = Trust();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_connected is { } connected) return connected;
            ILogger logger = _loggers.CreateLogger<ZabbixWireClient>();
            ZabbixExchangeCallback sending, asking;
            IReadOnlyList<ZabbixServerNode>? nodes;
            if (_exchange is { } exchange)
            {
                nodes = string.IsNullOrWhiteSpace(Options.Server) ? null : ServerNodes();
                (sending, asking) = (exchange, exchange);
            }
            else
            {
                nodes = ServerNodes();
                _serverLink = Open(nodes, logger, trust);
                (sending, asking) = (_serverLink.Exchange(followRedirects: true), _serverLink.Exchange(followRedirects: false));
            }
            ResiliencePipeline request = RequestPipeline();
            (ZabbixSender, ZabbixServerWire) built = (
                new ZabbixSender(sending, nodes is null ? "the given exchange" : string.Join(", ", nodes), logger) { BatchSize = Options.BatchSize, MaxBatchBytes = Options.MaxBatchBytes, Pipeline = request },
                new ZabbixServerWire(asking, Options.Token, logger, _telemetry, nodes?[0], _time) { Pipeline = request });   // names a given exchange's failures
            _connected = built;
            return built;
        }
    }

    // An agent named as text, read at its first request: on the agent's port when it names none. Over a given exchange the
    // name only names the agent in logs and failures.
    private ZabbixGetter Getter(string agent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        return Getter(agent, ZabbixServerNode.Parse(agent, DefaultAgentPort, nameof(agent)));
    }

    private ZabbixGetter Getter(ZabbixServerNode node) => Getter(node.ToString(), node);

    // One getter for each agent, however it is named (web-01, WEB-01:10050, a DnsEndPoint), so what one learns holds for
    // every spelling. A client in a container lives as long as the process and may read from a whole fleet, so it
    // remembers MaxAgents agents at most: past that it forgets them all, and all a getter loses is that its agent speaks
    // plaintext. A forgotten getter owns no file or key (the client's trust is shared), so nothing needs releasing.
    private ZabbixGetter Getter(string agent, ZabbixServerNode node)
    {
        string named = node.ToString();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_getters.TryGetValue(named, out ZabbixGetter? known)) return known;
            CheckOptions();
        }
        ZabbixCertificateTrust? trust = Trust();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_getters.TryGetValue(named, out ZabbixGetter? known)) return known;
            ILogger logger = _loggers.CreateLogger<ZabbixWireClient>();
            ResiliencePipeline request = RequestPipeline();
            ZabbixGetter getter = _exchange is { } exchange
                ? new ZabbixGetter(exchange, agent, logger) { CheckTimeout = Options.CheckTimeout, Pipeline = request }
                : new ZabbixGetter(Open([node], logger, trust), named, logger) { CheckTimeout = Options.CheckTimeout, Pipeline = request };
            if (_getters.Count >= MaxAgents) _getters.Clear();
            _getters.Add(named, getter);
            return getter;
        }
    }

    // The pipeline every call runs through: the container's, or, for a client constructed without one, the client's own,
    // built from its options at its first request, which checked them. Called under the gate.
    private ResiliencePipeline RequestPipeline()
    {
        if (_pipelines is null)
        {
            _pipelines = ZabbixPipelines.Create(typeof(ZabbixWireClient), Microsoft.Extensions.Options.Options.DefaultName, Options.Resilience, _loggers, _time,
                new ZabbixPipelineRole(ZabbixConnectionRole.Request, ZabbixRetryGates.Request));
            _ownsPipelines = true;
        }
        return _pipelines.Get(ZabbixConnectionRole.Request);
    }

    // An agent's endpoint as a node; a port of 0 is no port, so it refuses one rather than guessing.
    private static ZabbixServerNode Node(DnsEndPoint agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (string.IsNullOrWhiteSpace(agent.Host)) throw new ArgumentException("The agent's endpoint names no host.", nameof(agent));
        if (agent.Port == 0) throw new ArgumentException("The agent's endpoint has port 0: give the agent's port, 10050 unless it listens elsewhere.", nameof(agent));
        return agent;
    }
}
