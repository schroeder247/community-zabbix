// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;

namespace Community.Zabbix.DotNet;

/// <summary>
/// One runtime instance the agent answers for: an attached process found by its port, or the agent's own process. Its name
/// is the one it was discovered with until it exits; its facts are its probe's; its state, its session's measures and the
/// time a key last named it change under its own lock, set by its session's loop and read by the keys.
/// </summary>
internal sealed class ZabbixDotNetApplication
{
    private readonly Lock _gate = new();
    private ZabbixDotNetMetricsState _state = ZabbixDotNetMetricsState.Idle;
    private ZabbixDotNetMeasures? _measures;
    private ZabbixDotNetSessionPlan? _plan;
    private ZabbixDotNetInProcessSource? _inProcess;
    private string? _otherInterval;
    private bool _seriesLimit;
    private bool _histogramLimit;
    private bool _countersForced;
    private DateTimeOffset? _refusedSince;
    private long _lastAsked;
    private long _errors;
    private TaskCompletionSource _restart = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>An application.</summary>
    /// <param name="name">Its name, sticky until it exits.</param>
    /// <param name="info">What its probe said, or its own process's facts.</param>
    /// <param name="serviceName">The <c>OTEL_SERVICE_NAME</c> its name came from; <see langword="null"/> when it came from elsewhere.</param>
    /// <param name="endpoint">Its port; <see langword="null"/> for the agent's own process.</param>
    /// <param name="startTime">When its process started; <see langword="null"/> when unknown.</param>
    public ZabbixDotNetApplication(string name, ZabbixDotNetProcessInfo info, string? serviceName, ZabbixDotNetEndpoint? endpoint, DateTimeOffset? startTime)
    {
        Name = name;
        Info = info;
        ServiceName = serviceName;
        Endpoint = endpoint;
        StartTime = startTime;
    }

    /// <summary>Its name.</summary>
    public string Name { get; }

    /// <summary>Its process's facts.</summary>
    public ZabbixDotNetProcessInfo Info { get; }

    /// <summary>Its process id, in its own PID namespace.</summary>
    public int ProcessId => (int)Info.ProcessId;

    /// <summary>The <c>OTEL_SERVICE_NAME</c> its name came from; <see langword="null"/> when it came from elsewhere.</summary>
    public string? ServiceName { get; }

    /// <summary>Its port; <see langword="null"/> for the agent's own process.</summary>
    public ZabbixDotNetEndpoint? Endpoint { get; }

    /// <summary>Whether it is the agent's own process, read in-process.</summary>
    public bool IsOwn => Endpoint is null;

    /// <summary>When its process started; <see langword="null"/> when unknown.</summary>
    public DateTimeOffset? StartTime { get; }

    /// <summary>
    /// Whether it's read from a runtime's event counters as well, from .NET 9: another tool's session holds the meters, a
    /// shared one with other settings or an unshared one. Read under its lock, as the session thread and the sweep write it.
    /// </summary>
    public bool CountersForced
    {
        get
        {
            lock (_gate) return _countersForced;
        }
    }

    /// <summary>
    /// When another tool's session first refused it the meters, a shared one with other settings or an unshared one, so the
    /// agent asks again an hour later; <see langword="null"/> when none has. Read under its lock, so it never tears.
    /// </summary>
    public DateTimeOffset? RefusedSince
    {
        get
        {
            lock (_gate) return _refusedSince;
        }
    }

    /// <summary>Its session's loop, while one runs; set and read by the registry under its lock.</summary>
    public Task? Loop { get; set; }

    /// <summary>What stops its session's loop, while one runs; set and read by the registry under its lock.</summary>
    public CancellationTokenSource? Stopping { get; set; }

    /// <summary>Its session's state.</summary>
    public ZabbixDotNetMetricsState State
    {
        get
        {
            lock (_gate) return _state;
        }
    }

    /// <summary>The time, on the agent's clock as a timestamp, a key last named it.</summary>
    public long LastAsked => Volatile.Read(ref _lastAsked);

    /// <summary>Its own process's listener, while it runs.</summary>
    public ZabbixDotNetInProcessSource? InProcess
    {
        get
        {
            lock (_gate) return _inProcess;
        }
    }

    /// <summary>Notes that a key named it now.</summary>
    /// <param name="timestamp">The agent's clock's timestamp.</param>
    public void Asked(long timestamp) => Volatile.Write(ref _lastAsked, timestamp);

    /// <summary>A task that completes when its session should restart: another plan, or another try at its own settings.</summary>
    /// <returns>The signal of the session about to start.</returns>
    public Task RestartRequestedAsync()
    {
        lock (_gate) return (_restart = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
    }

    /// <summary>Restarts its session, when one runs.</summary>
    public void Restart()
    {
        TaskCompletionSource restart;
        lock (_gate) restart = _restart;
        restart.TrySetResult();
    }

    /// <summary>Its session is starting, or reconnecting after a failure, with a new plan and new measures.</summary>
    /// <param name="plan">The session's plan.</param>
    /// <param name="measures">The session's measures.</param>
    /// <param name="reconnecting">Whether an earlier session failed.</param>
    public void Starting(ZabbixDotNetSessionPlan plan, ZabbixDotNetMeasures measures, bool reconnecting)
    {
        lock (_gate)
        {
            _state = reconnecting ? ZabbixDotNetMetricsState.Reconnecting : ZabbixDotNetMetricsState.Starting;
            _plan = plan;
            _measures = measures;
            _otherInterval = null;
            _seriesLimit = false;
            _histogramLimit = false;
        }
    }

    /// <summary>Its session started: values follow.</summary>
    public void Collecting()
    {
        lock (_gate)
        {
            if (_state is ZabbixDotNetMetricsState.Starting or ZabbixDotNetMetricsState.Reconnecting) _state = ZabbixDotNetMetricsState.Collecting;
        }
    }

    /// <summary>Its session failed and reconnects.</summary>
    public void Reconnecting()
    {
        lock (_gate) _state = ZabbixDotNetMetricsState.Reconnecting;
    }

    /// <summary>No session runs: no key named it for an hour, or the agent stopped.</summary>
    public void Idle()
    {
        lock (_gate)
        {
            _state = ZabbixDotNetMetricsState.Idle;
            _measures = null;
        }
    }

    /// <summary>Another tool's shared session runs with other settings: the agent reads what it publishes, at its interval.</summary>
    /// <param name="interval">That session's interval, in seconds, as the runtime wrote it.</param>
    /// <returns>Whether this is the session's first such refusal.</returns>
    public bool Shared(string? interval)
    {
        lock (_gate)
        {
            bool first = _state != ZabbixDotNetMetricsState.Shared;
            _state = ZabbixDotNetMetricsState.Shared;
            _otherInterval = interval;
            return first;
        }
    }

    /// <summary>
    /// Another tool's session refused it the meters at <paramref name="now"/>: the first refusal's time is kept, for the
    /// hourly retry, and with <paramref name="forceCounters"/> the runtime's counters are asked for too, once.
    /// </summary>
    /// <param name="now">When the refusal arrived.</param>
    /// <param name="forceCounters">Whether the runtime's counters stand in for its meter (from .NET 9, when the runtime is read).</param>
    /// <returns>Whether the counters are forced by this refusal, so the session restarts with them.</returns>
    public bool Refused(DateTimeOffset now, bool forceCounters)
    {
        lock (_gate)
        {
            _refusedSince ??= now;
            if (!forceCounters || _countersForced) return false;
            _countersForced = true;
            return true;
        }
    }

    /// <summary>
    /// Whether the agent asks for the meters with its own settings again: <paramref name="after"/> has passed since another
    /// tool's session first refused them. When it has, the refusal and the forced counters are forgotten, together.
    /// </summary>
    /// <param name="now">The sweep's time.</param>
    /// <param name="after">How long a refusal stands.</param>
    /// <returns>Whether the session restarts with the agent's own settings.</returns>
    public bool RetryDue(DateTimeOffset now, TimeSpan after)
    {
        lock (_gate)
        {
            if (_refusedSince is not { } since || now - since < after) return false;
            _refusedSince = null;
            _countersForced = false;
            return true;
        }
    }

    /// <summary>The runtime reached one of the session's limits.</summary>
    /// <param name="histograms">Whether it's the histograms' limit.</param>
    /// <returns>Whether this is the session's first report of that limit.</returns>
    public bool LimitReached(bool histograms)
    {
        lock (_gate)
        {
            bool first = histograms ? !_histogramLimit : !_seriesLimit;
            if (histograms) _histogramLimit = true;
            else _seriesLimit = true;
            return first;
        }
    }

    /// <summary>Counts an error the runtime reported.</summary>
    /// <returns>How many it has reported.</returns>
    public long Error() => Interlocked.Increment(ref _errors);

    /// <summary>Starts its own process's listener, unless one runs.</summary>
    /// <param name="start">Starts the listener.</param>
    /// <returns>Whether this call started it.</returns>
    public bool TryListen(Func<ZabbixDotNetInProcessSource> start)
    {
        ArgumentNullException.ThrowIfNull(start);
        lock (_gate)
        {
            if (_inProcess is not null) return false;
            _inProcess = start();
            _state = ZabbixDotNetMetricsState.Collecting;
            return true;
        }
    }

    /// <summary>Its own process's listener stopped; the caller disposes it.</summary>
    /// <returns>The listener that ran, if one did.</returns>
    public ZabbixDotNetInProcessSource? StopListening()
    {
        lock (_gate)
        {
            ZabbixDotNetInProcessSource? source = _inProcess;
            _inProcess = null;
            _state = ZabbixDotNetMetricsState.Idle;
            return source;
        }
    }

    /// <summary>What every key answers from: the session's measures, or the own process's listener; nothing while no values can be read.</summary>
    /// <returns>The snapshot, and the session's state when it was taken.</returns>
    public (ZabbixDotNetSnapshot Snapshot, ZabbixDotNetMetricsState State) Read()
    {
        ZabbixDotNetMeasures? measures;
        ZabbixDotNetInProcessSource? inProcess;
        ZabbixDotNetMetricsState state;
        lock (_gate)
        {
            (measures, inProcess, state) = (_measures, _inProcess, _state);
        }
        if (inProcess is not null) return (inProcess.Snapshot(Name), state);
        if (measures is null || state is ZabbixDotNetMetricsState.Idle or ZabbixDotNetMetricsState.Starting or ZabbixDotNetMetricsState.Reconnecting)
            return (ZabbixDotNetSnapshot.Empty, state);
        return (measures.Snapshot(), state);
    }

    /// <summary>What <c>dotnet.app.info</c> reports of its session: state, plan, the other tool's interval, the limits, the GC and processors as the runtime logged them.</summary>
    /// <returns>The session's report.</returns>
    public ZabbixDotNetSessionReport Report()
    {
        lock (_gate)
        {
            return new ZabbixDotNetSessionReport(_state, _plan?.From, _otherInterval, _seriesLimit, _histogramLimit,
                _measures?.ProcessorCount, _measures?.ServerGc, _measures?.ConcurrentGc);
        }
    }

    /// <summary>The session's measures, when one runs.</summary>
    public ZabbixDotNetMeasures? Measures
    {
        get
        {
            lock (_gate) return _measures;
        }
    }

    /// <summary>The agent's own process: its facts read from the runtime it runs on.</summary>
    /// <param name="name">Its name, chosen as any application's.</param>
    /// <param name="serviceName">The <c>OTEL_SERVICE_NAME</c> the name came from, if it did.</param>
    /// <param name="info">Its facts.</param>
    /// <returns>The application.</returns>
    public static ZabbixDotNetApplication Own(string name, string? serviceName, ZabbixDotNetProcessInfo info)
    {
        DateTimeOffset? started;
        try
        {
            using Process self = Process.GetCurrentProcess();
            started = new DateTimeOffset(self.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception unreadable) when (unreadable is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            started = null;
        }
        return new ZabbixDotNetApplication(name, info, serviceName, endpoint: null, started);
    }
}

/// <summary>An application's session, as <c>dotnet.app.info</c>'s <c>metrics.state</c> says it.</summary>
internal enum ZabbixDotNetMetricsState
{
    /// <summary>No session: no key named it for an hour, or none yet.</summary>
    Idle,

    /// <summary>The first session is starting.</summary>
    Starting,

    /// <summary>The session runs.</summary>
    Collecting,

    /// <summary>Another tool's shared session runs with other settings, and the agent reads what it publishes.</summary>
    Shared,

    /// <summary>A session failed and the agent reconnects.</summary>
    Reconnecting,
}

/// <summary>What <c>dotnet.app.info</c> reports of an application's session.</summary>
/// <param name="State">The session's state.</param>
/// <param name="From">Where its values come from: <c>meters</c>, <c>eventcounters</c> or both; <see langword="null"/> before a plan.</param>
/// <param name="OtherInterval">Another tool's interval, when its shared session runs with other settings.</param>
/// <param name="SeriesLimit">Whether the runtime reported its series limit.</param>
/// <param name="HistogramLimit">Whether the runtime reported its histograms' limit.</param>
/// <param name="ProcessorCount">The processor count the runtime logged.</param>
/// <param name="ServerGc">The configured server GC switch.</param>
/// <param name="ConcurrentGc">The configured concurrent GC switch.</param>
internal sealed record ZabbixDotNetSessionReport(ZabbixDotNetMetricsState State, string? From, string? OtherInterval, bool SeriesLimit, bool HistogramLimit,
    int? ProcessorCount, bool? ServerGc, bool? ConcurrentGc);
