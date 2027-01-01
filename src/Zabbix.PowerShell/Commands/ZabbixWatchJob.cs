// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Runtime.CompilerServices;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Represents a running <see cref="ZabbixWatcher"/> as a PowerShell job. <c>Start-ZbxWatch</c> writes it and adds it to
/// the session's job repository, so <c>Get-Job</c> lists it, <c>Receive-Job</c> reads the values it collected,
/// <c>Wait-Job</c> waits for it to end and <c>Stop-Job</c> stops it.
/// </summary>
/// <remarks>
/// Its output is each <see cref="ZabbixValue"/> the watch reads, from its first read on, bounded at
/// <see cref="ZabbixWatchPlan.MaxItems"/> values: when nobody receives them, the oldest is dropped and counted in
/// <see cref="DroppedCount"/>, as the watcher's own readers are. A failed read of the server is an error record that carries the read's exception
/// (<see cref="ZabbixWatcher.LastPollFailure"/>) and its category, and the watch reads again at its next interval. A
/// watch ends <see cref="JobState.Stopped"/>: by <c>Stop-Job</c>, when its connection closes, when the runspace closes,
/// or on <c>Remove-Module</c>, which also removes it from the repository. A watch whose reader fails ends
/// <see cref="JobState.Failed"/>, with the failure as <see cref="JobStateInfo.Reason"/> and as an error record.
/// It is a <see cref="Job2"/>, as the engine's thread job is, because only a <see cref="Job2"/> may give the reason
/// for the state it sets. It runs from <c>Start-ZbxWatch</c>, so starting it again does nothing, and a watch can't be
/// suspended, resumed or unblocked.
/// </remarks>
public sealed class ZabbixWatchJob : Job2, IZabbixSessionKind<ZabbixWatchJob>
{
    // The jobs each runspace's Start-ZbxWatch added to its repository, for Remove-Module to take back out.
    private static readonly ConditionalWeakTable<Runspace, ConcurrentDictionary<ZabbixWatchJob, JobRepository>> s_added = [];

    private readonly ZabbixWatcher _watcher;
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
    private Exception? _reported;
    private Runspace? _addedIn;

    internal ZabbixWatchJob(string name, string scope, ZabbixWatcher watcher, ZabbixConnection connection, ZabbixSessions sessions)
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
        // The reader is registered here, on the calling thread, so the job sees every value from the moment it starts; a
        // watcher whose plan starts on its first reader begins its first read only now, so the job sees that read's too.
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

    /// <summary>The exception the latest read of the server failed with; <see langword="null"/> before any failed and once a read succeeds again.</summary>
    public Exception? LastPollFailure => _watcher.LastPollFailure;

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

    /// <summary>What the session runs: always <see cref="ZabbixSessionKind.Watch"/>.</summary>
    public ZabbixSessionKind Kind => ZabbixSessionKind.Watch;

    DateTimeOffset IZabbixSession.Started => _started;

    // A watch is a session of its own kind: Show-ZbxWatch's -Name completes the running watches' names.
    static string IZabbixSessionKind<ZabbixWatchJob>.KindName => "watch";

    /// <summary>
    /// Stops the watch: it reads no more, and the job is <see cref="JobState.Stopped"/> when this returns, keeping what it
    /// collected for <c>Receive-Job</c>. The watcher's disposal finishes on its own, kept with the runspace's other stops.
    /// </summary>
    public override void StopJob()
    {
        _sessions.Retire(this);
        _ = StopAsync();
    }

    /// <summary>Does nothing: the watch runs from the moment <c>Start-ZbxWatch</c> wrote it.</summary>
    public override void StartJob()
    {
    }

    /// <summary>Does nothing but say it is done: the watch runs from the moment <c>Start-ZbxWatch</c> wrote it.</summary>
    public override void StartJobAsync() => OnStartJobCompleted(new AsyncCompletedEventArgs(null, cancelled: false, null));

    /// <summary>Stops the watch, as <see cref="StopJob()"/> does.</summary>
    /// <param name="force">Not used: a watch stops at once.</param>
    /// <param name="reason">Not used.</param>
    public override void StopJob(bool force, string reason) => StopJob();

    /// <summary>Stops the watch, as <see cref="StopJob()"/> does, and then says it is done.</summary>
    public override void StopJobAsync()
    {
        StopJob();
        OnStopJobCompleted(new AsyncCompletedEventArgs(null, cancelled: false, null));
    }

    /// <summary>Stops the watch, as <see cref="StopJob()"/> does, and then says it is done.</summary>
    /// <param name="force">Not used: a watch stops at once.</param>
    /// <param name="reason">Not used.</param>
    public override void StopJobAsync(bool force, string reason) => StopJobAsync();

    /// <summary>Refused: a watch can't be suspended. <c>Stop-Job</c> ends it.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void SuspendJob() => throw NotSuspendable();

    /// <summary>Refused: a watch can't be suspended. <c>Stop-Job</c> ends it.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void SuspendJobAsync() => throw NotSuspendable();

    /// <summary>Refused: a watch can't be suspended. <c>Stop-Job</c> ends it.</summary>
    /// <param name="force">Not used.</param>
    /// <param name="reason">Not used.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void SuspendJob(bool force, string reason) => throw NotSuspendable();

    /// <summary>Refused: a watch can't be suspended. <c>Stop-Job</c> ends it.</summary>
    /// <param name="force">Not used.</param>
    /// <param name="reason">Not used.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void SuspendJobAsync(bool force, string reason) => throw NotSuspendable();

    /// <summary>Refused: a watch is never suspended, so there is nothing to resume.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void ResumeJob() => throw NotSuspendable();

    /// <summary>Refused: a watch is never suspended, so there is nothing to resume.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void ResumeJobAsync() => throw NotSuspendable();

    /// <summary>Refused: a watch never blocks on input.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void UnblockJob() => throw new NotSupportedException("A watch never blocks on input.");

    /// <summary>Refused: a watch never blocks on input.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void UnblockJobAsync() => throw new NotSupportedException("A watch never blocks on input.");

    private static NotSupportedException NotSuspendable() => new("A watch can't be suspended or resumed; Stop-Job ends it and Start-ZbxWatch starts another.");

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
    private Task StopAsync() => EndAsync(failure: null);

    // Ends the job: Stopped when asked to stop, Failed with the reason when its reader failed. The first end wins, so a
    // watch stopped by Stop-Job stays Stopped whatever its reader does after.
    private Task EndAsync(Exception? failure)
    {
        lock (_stopGate)
        {
            if (_stopping is { } stopping) return stopping;
            _stopping = DisposeWatcherAsync();
        }
        PSEndTime = _time.GetLocalNow().DateTime;
        if (failure is null) SetJobState(JobState.Stopped);
        else SetJobState(JobState.Failed, failure);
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
        Exception? failure = null;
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
            // The reader itself failed, not one poll: the job cannot go on, so it keeps the failure and ends Failed.
            failure = readFailed;
            Error.Add(new ErrorRecord(readFailed, "ZabbixWatchReadFailed", CategoryOf(readFailed), Name));
        }
        finally
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }
        // The watcher ended on its own (its client was disposed), or its reader failed: the job ends with it.
        if (!_reading.IsCancellationRequested) _ = EndAsync(failure);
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

    // One record per check that found a new failure, carrying the latest one's own exception. The watcher keeps the
    // exception before it counts it, so a count that went up has its cause, unless a later read succeeded and cleared it,
    // or this check already reported it.
    private long Report(long reported)
    {
        long failed = FailedPollCount;
        if (failed > reported)
        {
            Exception? failure = _watcher.LastPollFailure;
            if (failure is null)
            {
                var exception = new InvalidOperationException(string.Format(CultureInfo.InvariantCulture,
                    "{0} read(s) of the server by watch '{1}' failed ({2} in all), and a later read succeeded; it reads every {3}.", failed - reported, Name, failed, Plan.Interval));
                Error.Add(new ErrorRecord(exception, "ZabbixWatchReadFailed", ErrorCategory.ReadError, Name));
            }
            else if (!ReferenceEquals(failure, _reported))
            {
                _reported = failure;
                Error.Add(new ErrorRecord(failure, "ZabbixWatchReadFailed", CategoryOf(failure), Name));
            }
        }
        return failed;
    }

    // The category the commands give the same failure, so an expired token is an AuthenticationError here too.
    private static ErrorCategory CategoryOf(Exception failure)
        => ZabbixErrors.CategoryOf(failure) is var category && category != ErrorCategory.NotSpecified ? category : ErrorCategory.ReadError;
}
