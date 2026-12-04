// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Globalization;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Runtime.CompilerServices;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Represents a running <see cref="IZabbixWatcher"/> as a PowerShell job. <c>Start-ZbxWatch</c> writes it and adds it to
/// the session's job repository, so <c>Get-Job</c> lists it, <c>Receive-Job</c> reads the values it collected,
/// <c>Wait-Job</c> waits for it to end and <c>Stop-Job</c> stops it.
/// </summary>
/// <remarks>
/// Its output is each <see cref="ZabbixValue"/> the watch reads, bounded at <see cref="ZabbixWatchPlan.MaxItems"/>
/// values: when nobody receives them, the oldest is dropped and counted in <see cref="DroppedCount"/>, as the watcher's
/// own readers are. A failed read of the server is an error record, and the watch reads again at its next interval. A
/// watch ends <see cref="JobState.Stopped"/>: by <c>Stop-Job</c>, when its connection closes, when the runspace closes,
/// or on <c>Remove-Module</c>, which also removes it from the repository.
/// </remarks>
public sealed class ZabbixWatchJob : Job, IZabbixSession
{
    // The jobs each runspace's Start-ZbxWatch added to its repository, for Remove-Module to take back out.
    private static readonly ConditionalWeakTable<Runspace, ConcurrentDictionary<ZabbixWatchJob, JobRepository>> s_added = [];

    private readonly IZabbixWatcher _watcher;
    private readonly ZabbixSessions _sessions;
    private readonly ZabbixPowerShellTelemetry _telemetry;
    private readonly CancellationTokenSource _reading = new();
    private readonly Lock _stopGate = new();
    private readonly TimeProvider _time;
    private Task? _stopping;
    private readonly Lock _outputGate = new();
    private readonly DateTimeOffset _started;
    // Null only while the constructor starts them: a stop that comes that early has nothing of theirs to wait for.
    private readonly Task? _pump;
    private readonly Task? _failures;
    private long _dropped;
    private Runspace? _addedIn;

    internal ZabbixWatchJob(string name, string scope, IZabbixWatcher watcher, ZabbixConnection connection, ZabbixSessions sessions)
        : base(scope, name)
    {
        _watcher = watcher;
        _sessions = sessions;
        Connection = connection;
        Location = connection.Name;
        PSJobTypeName = "ZabbixWatch";
        TimeProvider time = connection.Time;
        _time = time;
        _started = time.GetUtcNow();
        PSBeginTime = _started.LocalDateTime;
        _telemetry = new ZabbixPowerShellTelemetry(meters: null, time);
        _telemetry.FinishSessionPhase(_telemetry.StartSessionPhase("Watch", name, "start"));
        // The reader is registered here, on the calling thread, so the job sees every value from the moment it starts.
        IAsyncEnumerator<ZabbixValue> reader = watcher.GetAsyncEnumerator(_reading.Token);
        SetJobState(JobState.Running);
        _pump = PumpAsync(reader);
        _failures = ReportFailuresAsync(time);
    }

    /// <summary>The plan being observed.</summary>
    public ZabbixWatchPlan Plan => _watcher.Plan;

    /// <summary>The latest value of every item seen so far: a snapshot, one value per host and key.</summary>
    public IReadOnlyCollection<ZabbixValue> Current => [.. _watcher.Current.Values];

    /// <summary>How many reads of the server succeeded.</summary>
    public long SucceededPollCount => _watcher.SucceededPollCount;

    /// <summary>How many reads of the server failed (each an error record of the job; the watch reads again at its next interval).</summary>
    public long FailedPollCount => _watcher.FailedPollCount;

    /// <summary>How many values were dropped, oldest first, because the job held <see cref="ZabbixWatchPlan.MaxItems"/> values nobody had received.</summary>
    public long DroppedCount => _watcher.DroppedCount + Interlocked.Read(ref _dropped);

    /// <summary>The connection the watch reads through; it stops when that connection closes.</summary>
    internal ZabbixConnection Connection { get; }

    /// <summary>The name of the connection the watch reads through.</summary>
    public override string Location { get; }

    /// <summary>The counts of reads that succeeded and failed and of values dropped.</summary>
    public override string StatusMessage
        => string.Format(CultureInfo.InvariantCulture, "succeeded={0} failed={1} dropped={2}", SucceededPollCount, FailedPollCount, DroppedCount);

    /// <summary>Whether the job holds values or errors <c>Receive-Job</c> has not read.</summary>
    public override bool HasMoreData => Output.Count > 0 || Error.Count > 0;

    DateTimeOffset IZabbixSession.Started => _started;

    /// <summary>
    /// Stops the watch: it reads no more, and the job is <see cref="JobState.Stopped"/> when this returns, keeping what it
    /// collected for <c>Receive-Job</c>. The watcher's disposal finishes on its own, kept with the runspace's other stops.
    /// </summary>
    public override void StopJob()
    {
        _sessions.Retire(this);
        _ = StopAsync();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopJob();
            if (_addedIn is { } runspace && s_added.TryGetValue(runspace, out ConcurrentDictionary<ZabbixWatchJob, JobRepository>? added)) added.TryRemove(this, out _);
            _reading.Dispose();
        }
        base.Dispose(disposing);
    }

    // The session's stop: the connection closed, or the runspace did. The job stays in the repository, Stopped.
    ValueTask IAsyncDisposable.DisposeAsync() => new(StopAsync());

    /// <summary>Adds the job to <paramref name="repository"/>, where <c>Get-Job</c> finds it and <c>Remove-Module</c> removes it.</summary>
    /// <param name="runspace">The runspace whose module started it.</param>
    /// <param name="repository">That runspace's job repository.</param>
    internal void AddTo(Runspace runspace, JobRepository repository)
    {
        repository.Add(this);
        _addedIn = runspace;
        s_added.GetOrCreateValue(runspace)[this] = repository;
    }

    /// <summary>Stops and removes from their repository every watch job <paramref name="runspace"/>'s <c>Start-ZbxWatch</c> added: the module is being removed.</summary>
    /// <param name="runspace">The runspace.</param>
    internal static void RemoveAll(Runspace runspace)
    {
        if (!s_added.TryGetValue(runspace, out ConcurrentDictionary<ZabbixWatchJob, JobRepository>? added)) return;
        s_added.Remove(runspace);
        foreach ((ZabbixWatchJob job, JobRepository repository) in added)
        {
            job.StopJob();
            if (repository.GetJob(job.InstanceId) is not null) repository.Remove(job);
            job.Dispose();
        }
    }

    // Stops reading at once and is Stopped when it returns, whoever asks first; every caller gets the same disposal to await.
    private Task StopAsync()
    {
        lock (_stopGate)
        {
            if (_stopping is { } stopping) return stopping;
            _stopping = DisposeWatcherAsync();
        }
        PSEndTime = _time.GetLocalNow().DateTime;
        SetJobState(JobState.Stopped);
        return _stopping;
    }

    // The watcher's poll was cancelled with the disposal's first step; what is left is waiting for it to end.
    private async Task DisposeWatcherAsync()
    {
        ZabbixOperation stopping = _telemetry.StartSessionPhase("Watch", Name, "stop");
        Exception? failure = null;
        try
        {
            // The watcher marks its poll cancelled before its first await, so the watch reads nothing more once StopAsync
            // returns; the job's own reader and failure check end after it.
            ValueTask watcherStopped = _watcher.DisposeAsync();
            await _reading.CancelAsync().ConfigureAwait(false);
            await watcherStopped.ConfigureAwait(false);
            await Task.WhenAll(_pump ?? Task.CompletedTask, _failures ?? Task.CompletedTask).ConfigureAwait(false);
        }
        catch (Exception stopFailed) when (stopFailed is not OutOfMemoryException)
        {
            // No command is left to throw to: the job keeps the failure as an error record.
            failure = stopFailed;
            Error.Add(new ErrorRecord(stopFailed, "ZabbixWatchStopFailed", ErrorCategory.CloseError, Name));
        }
        _telemetry.FinishSessionPhase(stopping, failure);
        _telemetry.Dispose();
    }

    private async Task PumpAsync(IAsyncEnumerator<ZabbixValue> reader)
    {
        try
        {
            while (await reader.MoveNextAsync().ConfigureAwait(false)) Write(reader.Current);
        }
        catch (OperationCanceledException) when (_reading.IsCancellationRequested)
        {
            // stopped
        }
        catch (Exception readFailed) when (readFailed is not OutOfMemoryException)
        {
            // The reader itself failed, not one poll: the job cannot go on, so it keeps the failure and stops.
            Error.Add(new ErrorRecord(readFailed, "ZabbixWatchReadFailed", ErrorCategory.ReadError, Name));
        }
        finally
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }
        // The watcher ended on its own (its client was disposed): the job ends with it.
        if (!_reading.IsCancellationRequested) _ = StopAsync();
    }

    // The job's output is bounded as a watcher's reader is: the oldest value goes when it is full.
    private void Write(ZabbixValue value)
    {
        lock (_outputGate)
        {
            if (Output.Count >= Plan.MaxItems)
            {
                Output.RemoveAt(0);
                Interlocked.Increment(ref _dropped);
            }
            Output.Add(PSObject.AsPSObject(value));
        }
    }

    // The watcher logs a failed read and goes on; the job also writes it as an error record, checked once an interval.
    private async Task ReportFailuresAsync(TimeProvider time)
    {
        long reported = 0;
        try
        {
            using var timer = new PeriodicTimer(Plan.Interval, time);
            while (await timer.WaitForNextTickAsync(_reading.Token).ConfigureAwait(false)) reported = Report(reported);
        }
        catch (OperationCanceledException) when (_reading.IsCancellationRequested)
        {
            // stopped
        }
    }

    private long Report(long reported)
    {
        long failed = FailedPollCount;
        if (failed > reported)
        {
            var exception = new InvalidOperationException(string.Format(CultureInfo.InvariantCulture,
                "{0} read(s) of the server by watch '{1}' failed ({2} in all); it reads again every {3}.", failed - reported, Name, failed, Plan.Interval));
            Error.Add(new ErrorRecord(exception, "ZabbixWatchReadFailed", ErrorCategory.ReadError, Name));
        }
        return failed;
    }
}
