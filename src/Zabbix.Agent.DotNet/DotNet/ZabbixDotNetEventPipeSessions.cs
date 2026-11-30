// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net.Sockets;
using Microsoft.Diagnostics.Tracing;

namespace Community.Zabbix.DotNet;

/// <summary>
/// Runs an application's EventPipe session on the package's own connections (<see cref="ZabbixDotNetIpcClient"/>): the session
/// starts with CollectTracing2 or CollectTracing3 on a connection to the endpoint's exact address, TraceEvent's
/// <see cref="EventPipeEventSource"/> reads the events that stream back on that connection with a handler on every event, and
/// its blocking <see cref="EventPipeEventSource.Process"/> runs on a long-running task of its own, as dotnet/diagnostics runs a
/// metrics pipeline (<c>DiagnosticsEventPipeProcessor.cs</c>, <c>EventPipeStreamProvider.cs</c>).
/// </summary>
/// <remarks>
/// <see cref="EventPipeEventSource.Process"/> is synchronous: it reads the stream until it ends. One long-running task per session
/// holds it, as dotnet-monitor does, at most one per application the agent reads. Stopping sends StopTracing on a second
/// connection within a deadline, so the application's metrics reference count falls and the runtime ends the stream; then
/// TraceEvent is asked to stop processing and the session's connection is closed. A process that's gone fails the stop, which is
/// swallowed as dotnet/diagnostics swallows it.
/// </remarks>
/// <param name="time">The agent's clock, which the stop's deadline runs on.</param>
internal sealed class ZabbixDotNetEventPipeSessions(TimeProvider time) : IZabbixDotNetSessionFactory
{
    /// <summary>How long a session's stop may take before the stream is closed anyway.</summary>
    internal static TimeSpan StopDeadline { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a session's start may wait for the runtime's answer, the connection timeout Microsoft's client uses. A runtime
    /// answers at once; a port that doesn't fails the start, and the session's loop tries again later instead of waiting on it.
    /// </summary>
    internal static TimeSpan StartDeadline { get; } = TimeSpan.FromSeconds(30);

    /// <inheritdoc/>
    /// <exception cref="TimeoutException">The runtime didn't answer within <see cref="StartDeadline"/>.</exception>
    public async Task<IZabbixDotNetSession> StartAsync(ZabbixDotNetEndpoint endpoint, ZabbixDotNetSessionPlan plan, Action<ZabbixDotNetEvent> sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(plan);
        using var timed = new CancellationTokenSource(StartDeadline, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timed.Token);
        ulong session;
        Stream events;
        try
        {
            (session, events) = await ZabbixDotNetIpcClient.CollectTracingAsync(endpoint, plan, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException late) when (timed.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(string.Create(CultureInfo.InvariantCulture, $"The runtime didn't answer the session's start within {StartDeadline.TotalSeconds} seconds."), late);
        }
        return Running.Start(endpoint, session, events, plan.Filter, sink, time);
    }

    /// <summary>A started session: its stream read on its own long-running task until it ends.</summary>
    private sealed class Running : IZabbixDotNetSession
    {
        private readonly ZabbixDotNetEndpoint _endpoint;
        private readonly ulong _session;
        private readonly Stream _events;
        private readonly ZabbixDotNetSessionFilter _filter;
        private readonly Action<ZabbixDotNetEvent> _sink;
        private readonly TimeProvider _time;
        private EventPipeEventSource? _source;
        private int _eventsLost;
        private int _stopped;
        private int _disposed;

        private Running(ZabbixDotNetEndpoint endpoint, ulong session, Stream events, ZabbixDotNetSessionFilter filter, Action<ZabbixDotNetEvent> sink, TimeProvider time)
        {
            _endpoint = endpoint;
            _session = session;
            _events = events;
            _filter = filter;
            _sink = sink;
            _time = time;
            Completion = Task.CompletedTask;
        }

        public Task Completion { get; private set; }

        public int EventsLost => Volatile.Read(ref _eventsLost);

        public static Running Start(ZabbixDotNetEndpoint endpoint, ulong session, Stream events, ZabbixDotNetSessionFilter filter, Action<ZabbixDotNetEvent> sink, TimeProvider time)
        {
            var running = new Running(endpoint, session, events, filter, sink, time);
            // A blocking read for the session's lifetime: a long-running task, which takes a thread of its own rather than the pool's.
            running.Completion = Task.Factory.StartNew(static state => (state as Running)?.Process(), running, CancellationToken.None,
                TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
            return running;
        }

        public async Task StopAsync()
        {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
            using var deadline = new CancellationTokenSource(StopDeadline, _time);
            try
            {
                await ZabbixDotNetIpcClient.StopTracingAsync(_endpoint, _session, deadline.Token).ConfigureAwait(false);
            }
            catch (Exception gone) when (gone is IOException or SocketException or TimeoutException or PlatformNotSupportedException or ObjectDisposedException)
            {
                // The process ended before the stop reached it, its port is gone with it, or its session had ended: there is
                // nothing to stop. A runtime's error reply is an IOException too (ZabbixDotNetIpcException).
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                // The process didn't answer the stop in time: the stream is closed below all the same.
            }
            Volatile.Read(ref _source)?.StopProcessing();
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            await StopAsync().ConfigureAwait(false);
            // Closing the session's connection ends a read the stop didn't: Process returns, or throws into Completion, which the
            // loop reads.
            await _events.DisposeAsync().ConfigureAwait(false);
        }

        private void Process()
        {
            using var source = new EventPipeEventSource(_events);
            source.Dynamic.All += OnEvent;
            Volatile.Write(ref _source, source);
            try
            {
                if (Volatile.Read(ref _stopped) == 0) source.Process();
            }
            finally
            {
                Volatile.Write(ref _eventsLost, source.EventsLost);
                Volatile.Write(ref _source, null);
            }
        }

        private void OnEvent(TraceEvent traceEvent)
        {
            if (ZabbixDotNetTraceEvents.Read(traceEvent) is { } raw && ZabbixDotNetMeterEvents.Read(raw, _filter) is { } read) _sink(read);
        }
    }
}
