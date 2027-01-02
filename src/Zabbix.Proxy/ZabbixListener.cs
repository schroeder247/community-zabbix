// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.IO.Pipelines;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.RateLimiting;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.Protocol;
using Community.Zabbix.Listening;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Accepts Zabbix connections and serves one framed request per connection through a handler.
/// </summary>
/// <remarks>
/// <see cref="CreateBuilder"/> builds one on Kestrel's socket transport, and
/// <see cref="ZabbixListenerServiceCollectionExtensions.AddZabbixListener"/> registers one in an application's host, which
/// runs it. A constructor without a transport builds on Kestrel's socket transport too; one with a transport takes the
/// caller's <see cref="IConnectionListenerFactory"/>, an in-memory one in a test. It refuses a peer outside
/// <see cref="ZabbixListenerOptions.AllowedPeers"/>, leases a slot from a per-peer partition and a global concurrency
/// limiter, admits the connection's protection against <see cref="ZabbixListenerOptions.TlsAccept"/>, then hands the
/// first frame to the handler and writes the reply; a handler fault is answered <c>failed</c>.
/// <see cref="StartAsync"/> binds and starts accepting, and <see cref="StopAsync"/> stops accepting, waits for the
/// connections in flight and releases the port.
/// <para>It owns its accept loop rather than using Kestrel's connection pipeline because <c>KestrelServer</c> needs a
/// web host, which every trapper, passive agent and passive proxy consumer would then have to host. It publishes the
/// equivalent instruments itself, on the <see cref="ZabbixTelemetryNames.Listener"/> meter.</para>
/// <para>
/// A listener the application's container builds is the container's: whoever resolves it shares it, a caller's
/// <see cref="Dispose"/> or <see cref="DisposeAsync"/> leaves it running, and the container disposes it. A listener you
/// construct, or build with its builder, is yours to dispose.
/// </para>
/// </remarks>
public sealed class ZabbixListener : IHostedLifecycleService, IAsyncDisposable, IDisposable
{
    /// <summary>
    /// The service key the listeners' <see cref="IConnectionListenerFactory"/> is registered under
    /// (<see cref="ZabbixSocketTransportServiceCollectionExtensions.AddZabbixSocketTransport"/>), apart from a web
    /// application's own; an application registers another transport under this key to replace it.
    /// </summary>
    public const string TransportKey = "Zabbix";

    private readonly ZabbixListenerOptions _options;
    private readonly ZabbixConversationCallback _conversation;
    private readonly IConnectionListenerFactory _transport;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ZabbixListenerTelemetry _telemetry;
    private readonly ConcurrentDictionary<ConnectionContext, Task> _inFlight = new();      // each connection being handled, until its handling ends
    private readonly CancellationTokenSource _stopping = new();
    private readonly ZabbixLogOnce<(IPAddress Peer, string Rejection)> _refusals;       // 6003: each peer and code once an hour
    private readonly ZabbixLogOnce<(IPAddress Peer, Type Failure)> _failures;           // 6002: each peer and failure kind once an hour
    private readonly ZabbixLogOnce<string> _unresolved;                                 // 6006: each allowed name that did not resolve once an hour
    private Admission? _admission;                                                         // what StartingAsync built; null before it
    private int _active;
    private bool _started;
    private bool _disposed;
    private int _shared;                                                                // the container's: a caller's dispose leaves it running
    private int _released;                                                              // the container let it go
    private IConnectionListener[]? _listeners;                                          // a socket per endpoint; null before the bind and after the release
    private IDisposable? _container;                                                    // the builder's, disposed with the listener
    private Task _accepting = Task.CompletedTask;

    /// <summary>
    /// Starts a builder for a listener on Kestrel's socket transport: where it binds, who may connect, and what answers a
    /// request. In an application with a host, <see cref="ZabbixListenerServiceCollectionExtensions.AddZabbixListener"/>
    /// returns a builder with the same verbs.
    /// </summary>
    /// <returns>A builder whose <see cref="ZabbixListenerBuilder.Build"/> returns the listener.</returns>
    /// <example>
    /// <code language="csharp">
    /// await using ZabbixListener listener = ZabbixListener.CreateBuilder()
    ///     .ListenAnyIP(10051)
    ///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    ///     .OnRequest(trapper.Handler)
    ///     .Build();
    /// </code>
    /// </example>
    public static ZabbixListenerBuilder CreateBuilder() => new();

    /// <summary>
    /// A listener on Kestrel's socket transport that answers with <paramref name="handler"/>, on the system clock, silent,
    /// counting on an owned meter.
    /// </summary>
    /// <param name="options">Where and how; validated when the listener starts, not here.</param>
    /// <param name="handler">What a request gets back.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="handler"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// var options = new ZabbixListenerOptions { Address = "127.0.0.1", Port = 10051 };
    /// options.AllowedPeers.Add("127.0.0.1");
    /// await using var listener = new ZabbixListener(options, trapper.Handler);
    /// await listener.StartAsync();
    /// </code>
    /// </example>
    public ZabbixListener(ZabbixListenerOptions options, ZabbixRequestCallback handler)
        : this(options, handler, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>
    /// A listener on Kestrel's socket transport that answers with <paramref name="handler"/>, with the application's logging,
    /// clock and meters.
    /// </summary>
    /// <param name="options">Where and how; validated when the listener starts, not here.</param>
    /// <param name="handler">What a request gets back.</param>
    /// <param name="loggers">Where to log, the transport's logging included; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock deadlines run on; the system clock by default.</param>
    /// <param name="meters">Where to count; an owned meter when <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="handler"/> is <see langword="null"/>.</exception>
    public ZabbixListener(ZabbixListenerOptions options, ZabbixRequestCallback handler, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(options, ZabbixConversationContext.Reply(handler), loggers, time, meters)
    {
    }

    /// <summary>
    /// A listener on Kestrel's socket transport that hands each connection, after its first frame, to
    /// <paramref name="conversation"/>, on the system clock, silent, counting on an owned meter.
    /// </summary>
    /// <param name="options">Where and how.</param>
    /// <param name="conversation">What a connection is: the frames after the first, both ways.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="conversation"/> is <see langword="null"/>.</exception>
    public ZabbixListener(ZabbixListenerOptions options, ZabbixConversationCallback conversation)
        : this(options, conversation, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>
    /// A listener on Kestrel's socket transport that hands each connection, after its first frame, to
    /// <paramref name="conversation"/>, with the application's logging, clock and meters.
    /// </summary>
    /// <param name="options">Where and how.</param>
    /// <param name="conversation">What a connection is: the frames after the first, both ways.</param>
    /// <param name="loggers">Where to log, the transport's logging included; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock deadlines run on; the system clock by default.</param>
    /// <param name="meters">Where to count; an owned meter when <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="conversation"/> is <see langword="null"/>.</exception>
    public ZabbixListener(ZabbixListenerOptions options, ZabbixConversationCallback conversation, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(options, conversation, ZabbixSocketTransport.Create(loggers ?? NullLoggerFactory.Instance), loggers, time, meters)
    {
    }

    /// <summary>A listener that answers with <paramref name="handler"/>, on the system clock, silent, counting on an owned meter.</summary>
    /// <param name="options">Where and how; validated when the listener starts, not here.</param>
    /// <param name="handler">What a request gets back.</param>
    /// <param name="transport">The connection layer; Kestrel's socket transport in a host.</param>
    public ZabbixListener(ZabbixListenerOptions options, ZabbixRequestCallback handler, IConnectionListenerFactory transport)
        : this(options, handler, transport, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>A listener that answers with <paramref name="handler"/>, with the application's logging, clock and meters.</summary>
    /// <param name="options">Where and how; validated when the listener starts, not here.</param>
    /// <param name="handler">What a request gets back.</param>
    /// <param name="transport">The connection layer; Kestrel's socket transport in a host.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock deadlines run on; the system clock by default.</param>
    /// <param name="meters">Where to count; an owned meter when <see langword="null"/>.</param>
    public ZabbixListener(ZabbixListenerOptions options, ZabbixRequestCallback handler, IConnectionListenerFactory transport, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(options, ZabbixConversationContext.Reply(handler), transport, loggers, time, meters)
    {
    }

    /// <summary>A listener that hands each connection, after its first frame, to <paramref name="conversation"/>, on the system clock, silent, counting on an owned meter.</summary>
    /// <param name="options">Where and how.</param>
    /// <param name="conversation">What a connection is: the frames after the first, both ways.</param>
    /// <param name="transport">The connection layer; Kestrel's socket transport in a host.</param>
    public ZabbixListener(ZabbixListenerOptions options, ZabbixConversationCallback conversation, IConnectionListenerFactory transport)
        : this(options, conversation, transport, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>
    /// A listener that hands each connection, after its first frame, to <paramref name="conversation"/>, with the
    /// application's logging, clock and meters.
    /// </summary>
    /// <param name="options">Where and how.</param>
    /// <param name="conversation">What a connection is: the frames after the first, both ways.</param>
    /// <param name="transport">The connection layer; Kestrel's socket transport in a host.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock deadlines run on; the system clock by default.</param>
    /// <param name="meters">Where to count; an owned meter when <see langword="null"/>.</param>
    public ZabbixListener(ZabbixListenerOptions options, ZabbixConversationCallback conversation, IConnectionListenerFactory transport, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(transport);
        _options = options;
        _conversation = conversation;
        _transport = transport;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)loggers?.CreateLogger<ZabbixListener>() ?? NullLogger<ZabbixListener>.Instance;
        _telemetry = new ZabbixListenerTelemetry(meters, _time);
        _refusals = new ZabbixLogOnce<(IPAddress, string)>(1024, TimeSpan.FromHours(1), _time);
        _failures = new ZabbixLogOnce<(IPAddress, Type)>(1024, TimeSpan.FromHours(1), _time);
        _unresolved = new ZabbixLogOnce<string>(1024, TimeSpan.FromHours(1), _time);
    }

    /// <summary>
    /// Where the listener is bound: an endpoint per socket, in the order of the options' endpoints, each with the port the
    /// platform picked for port <c>0</c>. Empty before <see cref="StartAsync"/> and after <see cref="StopAsync"/>.
    /// </summary>
    public IReadOnlyList<EndPoint> LocalEndPoints => Volatile.Read(ref _listeners) is { } listeners ? Array.ConvertAll(listeners, listener => listener.EndPoint) : [];

    /// <summary>Connections being handled now.</summary>
    public int InFlight => Volatile.Read(ref _active);

    /// <summary>Whether the listener is bound and its accept loop runs: started, and neither stopped nor ended by a fault.</summary>
    internal bool IsAccepting => _listeners is not null && Volatile.Read(ref _started) && !_accepting.IsCompleted;

    /// <summary>What certificate mode trusts and presents, once started; <see langword="null"/> before or without certificates.</summary>
    internal Protocol.ZabbixCertificateTrust? CertificateTrust => Volatile.Read(ref _admission)?.Acceptor.Certificate;

    /// <summary>
    /// What listens, in the words a failed bind names it with: <c>the passive agent 'web-01'</c>, <c>the listener 'intake'</c>.
    /// A listener made on its own is <c>the Zabbix listener</c>.
    /// </summary>
    internal string Owner { get; init; } = "the Zabbix listener";

    /// <summary>Keys accepted beside the options': a proxy's, which the server's configuration gives its hosts.</summary>
    internal IZabbixPskSource? ConfiguredPsks { get; init; }

    /// <summary>How an allowed-peer name is resolved; the system resolver, asynchronously. Tests substitute it.</summary>
    internal Func<string, CancellationToken, Task<IPAddress[]>> Resolver { get; init; } = Dns.GetHostAddressesAsync;

    /// <summary>
    /// Binds the ports and starts accepting connections. A second call does nothing: one listener runs one accept loop.
    /// </summary>
    /// <param name="cancellationToken">Cancels the bind.</param>
    /// <returns>A task that completes when the listener accepts connections; <see cref="LocalEndPoints"/> then names where it's bound.</returns>
    /// <exception cref="InvalidOperationException">
    /// The options don't validate: the message says what to set, and the <see cref="OptionsValidationException"/> inside holds
    /// each failure.
    /// </exception>
    /// <exception cref="IOException">
    /// An end point is already in use: the message names the listener and the end point, and the transport's own exception
    /// is inside.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The listener was disposed.</exception>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
        return StartCoreAsync(cancellationToken);
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        await OnStartingAsync(cancellationToken).ConfigureAwait(false);
        await OnStartAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Stops accepting connections, waits for the ones in flight until <paramref name="cancellationToken"/> is cancelled, when
    /// it cuts them, and releases the port. A listener that isn't bound is left as it is.
    /// </summary>
    /// <param name="cancellationToken">Ends the wait for the connections in flight.</param>
    /// <returns>A task that completes when the port is released.</returns>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _listeners) is null) return;
        try
        {
            await OnStoppingAsync(cancellationToken).ConfigureAwait(false);
            await OnStopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await OnStoppedAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // A host's phases: an application's host runs a listener its registration made, phase by phase, and a passive agent,
    // a proxy and a trapper run their own in their phases. A host without the lifecycle phases calls StartAsync alone,
    // which binds first.
    Task IHostedLifecycleService.StartingAsync(CancellationToken cancellationToken) => OnStartingAsync(cancellationToken);

    Task IHostedService.StartAsync(CancellationToken cancellationToken) => OnStartAsync(cancellationToken);

    Task IHostedLifecycleService.StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    Task IHostedLifecycleService.StoppingAsync(CancellationToken cancellationToken) => OnStoppingAsync(cancellationToken);

    Task IHostedService.StopAsync(CancellationToken cancellationToken) => OnStopAsync(cancellationToken);

    Task IHostedLifecycleService.StoppedAsync(CancellationToken cancellationToken) => OnStoppedAsync(cancellationToken);

    /// <summary>
    /// Validates the options and binds the port. Options that don't validate are the listener's state, as for every
    /// component (ADR 0010 section 3): an <see cref="InvalidOperationException"/> with the failures inside.
    /// </summary>
    /// <param name="cancellationToken">Cancels the bind.</param>
    internal async Task OnStartingAsync(CancellationToken cancellationToken)
    {
        Hosting.ZabbixOptionsCheck.RequireValid(nameof(ZabbixListener), _options, new ZabbixListenerOptionsValidator());
        var admission = new Admission(_options, _logger, _time, _telemetry, ConfiguredPsks);
        if (Interlocked.CompareExchange(ref _admission, admission, null) is not null)
        {
            admission.Dispose();                                                           // a second start keeps the first's
            return;
        }
        IConnectionListener[] listeners = await BindAsync(_options.GetEndPoints(), cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _listeners, listeners);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            foreach (IConnectionListener listener in listeners)
            {
                string bound = listener.EndPoint.ToString() ?? "an unnamed end point";
                ListenerLog.ListenerBound(_logger, bound, _options.TlsAccept, admission.Allowed);
            }
        }
    }

    // A socket per endpoint; when one can't bind, the ones already bound are released before the failure propagates.
    private async Task<IConnectionListener[]> BindAsync(IReadOnlyList<IPEndPoint> endPoints, CancellationToken cancellationToken)
    {
        var bound = new List<IConnectionListener>(endPoints.Count);
        try
        {
            foreach (IPEndPoint endPoint in endPoints)
                if (await BindAsync(endPoint, endPoints, cancellationToken).ConfigureAwait(false) is { } listener) bound.Add(listener);
        }
        catch
        {
            foreach (IConnectionListener listener in bound) await listener.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return [.. bound];
    }

    // Kestrel's own fallbacks on a host without IPv6: ListenAnyIP's [::] binds 0.0.0.0 instead, and ListenLocalhost's ::1
    // is left out while its 127.0.0.1 binds, with a warning that names it and the error. A port in use is never a reason to
    // fall back.
    private async Task<IConnectionListener?> BindAsync(IPEndPoint endPoint, IReadOnlyList<IPEndPoint> endPoints, CancellationToken cancellationToken)
    {
        try
        {
            return await BindOneAsync(endPoint, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not IOException and not OperationCanceledException
            && endPoint.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (endPoint.Address.Equals(IPAddress.IPv6Any))
                return await BindOneAsync(new IPEndPoint(IPAddress.Any, endPoint.Port), cancellationToken).ConfigureAwait(false);
            if (endPoint.Address.Equals(IPAddress.IPv6Loopback) && endPoints.Contains(new IPEndPoint(IPAddress.Loopback, endPoint.Port)))
            {
                ListenerLog.LoopbackSkipped(_logger, endPoint.ToString(), failure.Message);
                return null;
            }
            throw;
        }
    }

    // One bind. An end point in use is the failure an operator meets first (a Zabbix agent already on 10050, a second copy
    // of the application), and the transport's exception names neither who wanted the port nor, from a socket's own error,
    // which port: it becomes an IOException that names both, as Kestrel's own address binding does, with the transport's
    // exception inside. An IOException is never a reason to fall back to another address.
    private async Task<IConnectionListener> BindOneAsync(IPEndPoint endPoint, CancellationToken cancellationToken)
    {
        try
        {
            return await _transport.BindAsync(endPoint, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is AddressInUseException or System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.AddressAlreadyInUse })
        {
            string who = char.ToUpperInvariant(Owner[0]) + Owner[1..];
            throw new IOException($"{who} can't listen on {endPoint}: the address is already in use. Another process holds the port (a Zabbix agent or proxy, or another copy of this application): stop it, or listen on another port.", failure);
        }
    }

    /// <summary>Starts the accept loop, binding first when nothing has; a second call does nothing.</summary>
    /// <param name="cancellationToken">Cancels a bind this has to do.</param>
    internal async Task OnStartAsync(CancellationToken cancellationToken)
    {
        if (_listeners is null || _admission is null) await OnStartingAsync(cancellationToken).ConfigureAwait(false);
        if (_listeners is not { } listeners || _admission is not { } admission) throw new InvalidOperationException("The listener couldn't bind its ports.");
        if (Interlocked.Exchange(ref _started, true)) return;
        CancellationToken stopping = _stopping.Token;
        _accepting = Task.WhenAll(Array.ConvertAll(listeners, listener => AcceptAsync(listener, admission, stopping)));
    }

    /// <summary>Unbinds, so nothing more is accepted, and waits for the accept loop to end.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    internal async Task OnStoppingAsync(CancellationToken cancellationToken)
    {
        if (_listeners is { } listeners)
            foreach (IConnectionListener listener in listeners) await listener.UnbindAsync(cancellationToken).ConfigureAwait(false);   // no more accepts; the loops end
        try { await _accepting.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { /* the host gave up waiting */ }
    }

    /// <summary>Waits for the connections in flight; when the wait is cancelled, cuts them.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    internal async Task OnStopAsync(CancellationToken cancellationToken)
    {
        // What is in flight finishes within the host's shutdown timeout; after that it is cut.
        try { await Task.WhenAll(_inFlight.Values).WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { await _stopping.CancelAsync().ConfigureAwait(false); }
    }

    /// <summary>Releases the ports.</summary>
    /// <param name="cancellationToken">Not used.</param>
    internal async Task OnStoppedAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _listeners, null) is { } listeners)
            foreach (IConnectionListener listener in listeners) await listener.DisposeAsync().ConfigureAwait(false);
        ListenerLog.ListenerStopped(_logger);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The accept loop and every connection still being handled end before the admission (certificate trust, limiters)
    /// and the telemetry they use are released: each connection is cut at once by the stop and bounded by its own deadline.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        if (IsKept || Interlocked.Exchange(ref _disposed, true)) return;            // shared: its container releases it
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (Interlocked.Exchange(ref _listeners, null) is { } listeners)
            foreach (IConnectionListener listener in listeners) await listener.DisposeAsync().ConfigureAwait(false);
        await _accepting.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await Task.WhenAll(_inFlight.Values).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);   // faults were logged where they happened
        ReleaseHeld();
    }

    /// <summary>
    /// The synchronous form, for a container disposed synchronously: it releases the ports too. The transport's unbind is
    /// started here; Kestrel's socket listener closes its socket inside that call, so the port is free when this returns
    /// (<c>A_disposed_listener_releases_its_port</c>); a transport that unbinds asynchronously finishes just after.
    /// </summary>
    public void Dispose()
    {
        if (IsKept || Interlocked.Exchange(ref _disposed, true)) return;            // shared: its container releases it
        _stopping.Cancel();
        foreach (IConnectionListener listener in Interlocked.Exchange(ref _listeners, null) ?? [])
        {
            ValueTask unbinding = listener.DisposeAsync();
            if (!unbinding.IsCompletedSuccessfully) _ = ObserveUnbindAsync(unbinding, _logger);   // its fault is logged, never unobserved
        }
        ReleaseHeld();
    }

    private static async Task ObserveUnbindAsync(ValueTask unbinding, ILogger logger)
    {
        try { await unbinding.ConfigureAwait(false); }
        catch (Exception failure) when (failure is not OutOfMemoryException) { ListenerLog.UnbindFailed(logger, failure); }
    }

    private void ReleaseHeld()
    {
        _stopping.Dispose();
        _admission?.Dispose();
        _telemetry.Dispose();
        Interlocked.Exchange(ref _container, null)?.Dispose();
    }

    /// <summary>Gives the listener the container a <see cref="ZabbixListenerBuilder"/> built it in, to dispose with itself: the builder's caller owns it.</summary>
    /// <param name="container">The builder's container.</param>
    internal void OwnContainer(IDisposable container)
    {
        _container = container;
        Volatile.Write(ref _shared, 0);
    }

    /// <summary>Whether a dispose leaves the listener running: it's shared, and its container hasn't released it.</summary>
    private bool IsKept => Volatile.Read(ref _shared) != 0 && Volatile.Read(ref _released) == 0;

    /// <summary>Makes the listener its container's, which <see cref="ZabbixListenerOwner"/> releases.</summary>
    /// <returns>This listener.</returns>
    internal ZabbixListener Share()
    {
        Volatile.Write(ref _shared, 1);
        return this;
    }

    /// <summary>Releases the listener, shared or not: its container's disposal, through <see cref="ZabbixListenerOwner"/>.</summary>
    /// <returns>A task that completes when the listener is released.</returns>
    internal ValueTask ReleaseAsync()
    {
        Volatile.Write(ref _released, 1);
        return DisposeAsync();
    }

    /// <summary>Releases the listener at once, shared or not: its container's synchronous disposal.</summary>
    internal void Release()
    {
        Volatile.Write(ref _released, 1);
        Dispose();
    }

    private async Task AcceptAsync(IConnectionListener listener, Admission admission, CancellationToken stopping)
    {
        int failedInARow = 0;
        while (!stopping.IsCancellationRequested)
        {
            ConnectionContext? connection;
            try
            {
                connection = await listener.AcceptAsync(stopping).ConfigureAwait(false);
                failedInARow = 0;
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested) { break; }
            catch (ObjectDisposedException) { break; }                                        // disposed while accepting
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                // An accept that fails (out of descriptors, a reset before accept) must not end the loop silently: it is
                // logged and the loop goes on, backing off while the failures continue.
                ListenerLog.AcceptFailed(_logger, ++failedInARow, failure);
                try { await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(1000, 10 << Math.Min(failedInARow, 7))), _time, stopping).ConfigureAwait(false); }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested) { break; }
                continue;
            }
            if (connection is null) break;                                                    // unbound

            // Held before the handling starts, so a handling that ends at once still finds its entry to remove.
            _inFlight[connection] = Task.CompletedTask;
            Task handling = TrackAsync(connection, admission, stopping);
            _inFlight.TryUpdate(connection, handling, Task.CompletedTask);
        }
    }

    private async Task TrackAsync(ConnectionContext connection, Admission admission, CancellationToken stopping)
    {
        try
        {
            await HandleAsync(connection, admission, stopping).ConfigureAwait(false);
        }
        finally
        {
            _inFlight.TryRemove(connection, out _);
        }
    }

    private async Task HandleAsync(ConnectionContext connection, Admission admission, CancellationToken stopping)
    {
        IPAddress peer = (connection.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
        if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();                                // over IPv4 to a [::] socket: one peer, one partition
        long started = _time.GetTimestamp();
        using var expiry = new CancellationTokenSource(_options.Timeout, _time);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping, expiry.Token);
        // connection.ConnectionClosed is not linked in: Kestrel's socket transport fires it on the peer's FIN, and a peer
        // that half-closes after its request (nc -N, shutdown(SHUT_WR)) still reads the reply, as upstream reads one frame
        // and then writes (comms.c, zbx_tcp_recv then zbx_tcp_send). The FIN often arrives with the request, before the
        // read, so linking it even for the read loses the frame the pipe already holds. A peer that leaves outright ends
        // the read (the pipe completes) or the write (a reset); one queued for a slot waits out its deadline.
        // At the deadline (or when the host's patience is spent) a connection that has begun its reply is aborted, not
        // closed: a close drains the output first, which a peer that never reads never lets finish. One that has written
        // nothing is closed as usual (the abort of a socket with a receive pending is a reset).
        var conversing = new StrongBox<ZabbixConversationContext?>();
        using CancellationTokenRegistration cut = deadline.Token.UnsafeRegister(static state => CutIfWriting(((ConnectionContext, StrongBox<ZabbixConversationContext?>))state!), (connection, conversing));
        Interlocked.Increment(ref _active);
        try
        {
            await using (connection.ConfigureAwait(false))
            {
                // The per-peer partition refuses outright (no queue), by address, before anything costs more: a flood from
                // one address never multiplies the name lookups below.
                using RateLimitLease peerLease = admission.PerPeer.AttemptAcquire(peer);
                if (!peerLease.IsAcquired)
                {
                    Refuse(connection.LocalEndPoint, peer, ZabbixListenerRejection.PeerLimit);
                    return;
                }
                // Upstream checks the peer first (zbx_tcp_check_allowed_peers), then serves. A name is resolved here, per
                // connection, never on the accept loop. Lookups have a limit of their own, held only while the name is
                // resolved: peers from many addresses can't pile up lookups, and peers still to be admitted take no slot
                // from those that are, so a slow resolver never keeps out an address the list holds.
                if (!admission.Allowed.ContainsLiteral(peer))
                {
                    bool named = false;
                    if (admission.Allowed.Names.Count > 0)
                    {
                        using RateLimitLease lookup = await AcquireAsync(admission.Lookups, connection.LocalEndPoint, deadline.Token).ConfigureAwait(false);
                        if (!lookup.IsAcquired)
                        {
                            Refuse(connection.LocalEndPoint, peer, ZabbixListenerRejection.ListenerFull);
                            return;
                        }
                        named = await admission.Allowed.ContainsAsync(peer, Resolver, LogUnresolved, deadline.Token).ConfigureAwait(false);
                    }
                    if (!named)
                    {
                        Refuse(connection.LocalEndPoint, peer, ZabbixListenerRejection.PeerNotAllowed);
                        return;
                    }
                }
                // The global limiter queues up to its limit — a slot freeing is what admits the next connection, so a
                // flood waits or is refused, never handled unbounded.
                using RateLimitLease lease = await AcquireAsync(admission.Global, connection.LocalEndPoint, deadline.Token).ConfigureAwait(false);
                if (!lease.IsAcquired)
                {
                    Refuse(connection.LocalEndPoint, peer, ZabbixListenerRejection.ListenerFull);
                    return;
                }
                await ServeAsync(connection, admission.Acceptor, peer, started, expiry, conversing, deadline.Token).ConfigureAwait(false);
                if (deadline.IsCancellationRequested) CutIfWriting((connection, conversing));        // a write begun after the deadline fired
            }
        }
        catch (OperationCanceledException) when (expiry.IsCancellationRequested)
        {
            LogRefused(peer, ZabbixListenerRejection.Timeout);                                // before it was served (a slow name, a full listener)
        }
        catch (OperationCanceledException cancelled) when (stopping.IsCancellationRequested || cancelled is ConnectionAbortedException)
        {
            // the host stopping, or the connection cut: not an error
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            LogFailed(peer, failure);                                                         // a cancellation nobody here asked for too
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    // A slot that is free is taken at once and the connection is never queued; one that isn't counts the connection on
    // queued_connections until it gets a slot or gives up, as Kestrel counts a connection waiting to start.
    private async ValueTask<RateLimitLease> AcquireAsync(ConcurrencyLimiter limiter, EndPoint? local, CancellationToken deadline)
    {
        ValueTask<RateLimitLease> acquiring = limiter.AcquireAsync(1, deadline);
        if (acquiring.IsCompleted) return await acquiring.ConfigureAwait(false);
        TagList endpoint = ZabbixListenerTelemetry.Endpoint(local);
        _telemetry.Queued(endpoint);
        try
        {
            return await acquiring.ConfigureAwait(false);
        }
        finally
        {
            _telemetry.Dequeued(endpoint);
        }
    }

    private static void CutIfWriting((ConnectionContext Connection, StrongBox<ZabbixConversationContext?> Conversing) state)
    {
        if (Volatile.Read(ref state.Conversing.Value) is { Writing: true })
            state.Connection.Abort(new ConnectionAbortedException("the connection's deadline passed while its reply was unread"));
    }

    // A peer can repeat a refusal or a failure at will (a scanner, a flood, a misconfigured agent): each peer and code is
    // logged once an hour, and every one is still counted on the listener's meters (rejected_connections, the span).
    private void LogRefused(IPAddress peer, string rejection)
    {
        if (_logger.IsEnabled(LogLevel.Warning) && _refusals.ShouldLog((peer, rejection))) ListenerLog.PeerRefused(_logger, peer, rejection);
    }

    // A name that does not resolve fails every connection while the outage lasts: logged once an hour per name.
    private void LogUnresolved(string name, Exception failure)
    {
        if (_logger.IsEnabled(LogLevel.Warning) && _unresolved.ShouldLog(name)) ListenerLog.AllowedPeerUnresolved(_logger, name, failure);
    }

    private void LogFailed(IPAddress peer, Exception failure)
    {
        if (_logger.IsEnabled(LogLevel.Warning) && _failures.ShouldLog((peer, failure.GetType()))) ListenerLog.ConnectionFailed(_logger, peer, failure);
    }

    // Counted with the connection's local endpoint beside the reason, as Kestrel counts a rejected connection: on a listener
    // with several endpoints, the port says which one is refusing.
    private void Refuse(EndPoint? local, IPAddress peer, string rejection)
    {
        LogRefused(peer, rejection);
        _telemetry.Rejected(ZabbixListenerTelemetry.Endpoint(local), rejection);
    }

    private async Task ServeAsync(ConnectionContext connection, ZabbixTlsAcceptor acceptor, IPAddress peer, long started, CancellationTokenSource expiry, StrongBox<ZabbixConversationContext?> conversing, CancellationToken deadline)
    {
        ZabbixOperation operation = _telemetry.Accepted(connection.LocalEndPoint, connection.RemoteEndPoint);
        ZabbixTlsAcceptModes? security = null;
        string? tlsVersion = null;
        Exception? failure = null;
        string? errorType = null;
        Stream? owned = null;
        try
        {
            ZabbixAcceptedConnection accepted = await acceptor.AcceptAsync(connection.Transport, connection.LocalEndPoint, connection.RemoteEndPoint?.ToString() ?? "an unknown peer", deadline).ConfigureAwait(false);
            security = accepted.Security;
            tlsVersion = accepted.TlsProtocolVersion;
            owned = accepted.Owned;
            PipeReader reader = accepted.Transport.Input;
            PipeWriter writer = accepted.Transport.Output;
            ReadOnlyMemory<byte> request = await ZabbixHeader.ReadAsync(reader, _options.MaxPayloadBytes, cancellationToken: deadline).ConfigureAwait(false);
            TimeSpan granted = _options.Timeout;                                                  // the deadline, from the connection's start
            var conversation = new ZabbixConversationContext(new ZabbixRequest(request, connection.RemoteEndPoint, accepted.Identity), reader, writer, _options.MaxPayloadBytes, _options.Compress)
            {
                Lengthen = timeout =>
                {
                    // Lengthened, never shortened: a conversation asks for at least this much more, and the listener's own
                    // deadline still holds when it is later. The timer is the listener's clock.
                    TimeSpan elapsed = _time.GetElapsedTime(started);
                    if (expiry.IsCancellationRequested || elapsed + timeout <= granted) return;
                    expiry.CancelAfter(timeout);
                    granted = elapsed + timeout;
                },
            };
            Volatile.Write(ref conversing.Value, conversation);
            try
            {
                await ConverseAsync(conversation, peer, deadline).ConfigureAwait(false);
            }
            catch (Exception fault) when (fault is not OperationCanceledException || !deadline.IsCancellationRequested)
            {
                // Who cancelled decides, not the exception's type: a handler's own cancellation (a downstream call's
                // timeout) is a fault like any other; only the connection's deadline or the host stopping is not.
                // A handler fault: the peer is told, in the protocol's own words (unless the conversation had
                // already answered), and the fault is logged and traced.
                ListenerLog.HandlerFaulted(_logger, peer, fault);
                failure = fault;
                // The peer reads a fixed sentence: the fault's type names the application's internals (its storage, its
                // libraries), and it is already in the log and on the span.
                if (conversation.BytesWritten == 0) await conversation.WriteAsync(Failed("the request could not be processed"), deadline).ConfigureAwait(false);
            }
            await writer.CompleteAsync().ConfigureAwait(false);
            await reader.CompleteAsync().ConfigureAwait(false);
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                string word = ZabbixListenerTelemetry.Word(accepted.Security);
                double elapsed = _time.GetElapsedTime(started).TotalMilliseconds;
                ListenerLog.RequestHandled(_logger, peer, word, request.Length, (int)conversation.BytesWritten, elapsed);
            }
        }
        catch (ZabbixConnectionRefusedException refused)
        {
            Refuse(connection.LocalEndPoint, peer, refused.ErrorType);
            failure = refused;
        }
        catch (OperationCanceledException cancelled) when (expiry.IsCancellationRequested)
        {
            LogRefused(peer, ZabbixListenerRejection.Timeout);
            failure = cancelled;
            errorType = ZabbixListenerRejection.Timeout;
        }
        catch (OperationCanceledException cancelled) when (deadline.IsCancellationRequested || cancelled is ConnectionAbortedException)
        {
            failure = cancelled;                                                              // stopping or closed: Unset, not Error
        }
        catch (ZabbixNothingSentException)
        {
            // Whether the port answers is all a health probe of a container engine or a load balancer asks: no failure.
            ListenerLog.NothingSent(_logger, peer);
        }
        catch (Exception broken) when (broken is not OutOfMemoryException)
        {
            LogFailed(peer, broken);
            failure = broken;
        }
        finally
        {
            _telemetry.Closed(operation, security, tlsVersion, failure, errorType);
            if (owned is not null) await owned.DisposeAsync().ConfigureAwait(false);
        }
    }

    // The deadline holds even for a handler that does not observe its token: the connection is released at the deadline
    // and the handler is left to finish on its own; a fault it raises after that is logged, never unobserved.
    private async Task ConverseAsync(ZabbixConversationContext conversation, IPAddress peer, CancellationToken deadline)
    {
        ValueTask conversing = _conversation(conversation, deadline);
        if (conversing.IsCompleted)
        {
            await conversing.ConfigureAwait(false);
            return;
        }
        Task running = conversing.AsTask();
        try
        {
            await running.WaitAsync(deadline).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !running.IsCompleted)
        {
            _ = ObserveLateAsync(running, _logger, peer);                                   // its fault is logged, never unobserved
            throw;
        }
    }

    private static async Task ObserveLateAsync(Task running, ILogger logger, IPAddress peer)
    {
        try { await running.ConfigureAwait(false); }
        catch (Exception fault) when (!running.IsCanceled) { ListenerLog.HandlerFaultedLate(logger, peer, fault); }
    }

    /// <summary>The frame a Zabbix peer reads as a failure: <c>{"response":"failed","info":…}</c>.</summary>
    /// <param name="info">What went wrong, for the peer's log.</param>
    internal static ReadOnlyMemory<byte> Failed(string info)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("response"u8, "failed"u8);
            json.WriteString("info"u8, info);
            json.WriteEndObject();
        }
        return buffer.WrittenMemory;
    }

    // What StartingAsync builds before the port opens: the peer list, the TLS acceptor and the three limiters. Held as one
    // object, handed to the accept loop, so nothing after start reads a field that might not be set.
    private sealed class Admission : IDisposable
    {
        public Admission(ZabbixListenerOptions options, ILogger logger, TimeProvider time, ZabbixListenerTelemetry telemetry, IZabbixPskSource? configuredPsks)
        {
            Allowed = options.Allowed();
            Acceptor = new ZabbixTlsAcceptor(options, logger, time, telemetry, configuredPsks);
            Global = new ConcurrencyLimiter(new ConcurrencyLimiterOptions { PermitLimit = options.MaxConcurrentConnections, QueueLimit = options.MaxConcurrentConnections, QueueProcessingOrder = QueueProcessingOrder.OldestFirst });
            Lookups = new ConcurrencyLimiter(new ConcurrencyLimiterOptions { PermitLimit = options.MaxConcurrentConnections, QueueLimit = options.MaxConcurrentConnections, QueueProcessingOrder = QueueProcessingOrder.OldestFirst });
            int perPeer = options.MaxConnectionsPerPeer;
            PerPeer = PartitionedRateLimiter.Create<IPAddress, IPAddress>(peer => RateLimitPartition.GetConcurrencyLimiter(peer, _ => new ConcurrencyLimiterOptions { PermitLimit = perPeer, QueueLimit = 0 }));
        }

        public ZabbixAllowedPeers Allowed { get; }

        public ZabbixTlsAcceptor Acceptor { get; }

        public ConcurrencyLimiter Global { get; }

        /// <summary>The connections whose peer is being matched against a DNS name.</summary>
        public ConcurrencyLimiter Lookups { get; }

        public PartitionedRateLimiter<IPAddress> PerPeer { get; }

        public void Dispose()
        {
            Acceptor.Dispose();
            Global.Dispose();
            Lookups.Dispose();
            PerPeer.Dispose();
        }
    }
}
