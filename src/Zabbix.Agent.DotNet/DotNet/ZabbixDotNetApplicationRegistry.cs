// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Net.Sockets;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.DotNet;

/// <summary>
/// The .NET applications an agent answers for (docs/adr/0016-dotnet-application-monitoring.md, "Collection"): it scans for
/// diagnostics ports, probes each new one, names its application, and runs one session per application a key names, until
/// its process exits or no key has named it for an hour. The agent's own process is one application, read in-process.
/// </summary>
/// <remarks>
/// <para>A scan runs for <c>dotnet.app.discovery</c>, and for a key that names an unknown or an exited application at most
/// once an interval; concurrent requests share the scan running. Probes run at most eight at a time, each command within its
/// deadline. Discovery answers once every port the scan found is probed or failed, so it never leaves out an application still
/// being probed: a rule may disable a lost resource at once. A process the filter by name leaves out is remembered by its
/// name and port, never read, so <c>dotnet.app.running</c> answers for it.</para>
/// <para>Each application's session runs on a loop of its own: a session that ends while the process still answers reconnects
/// after 1, 2, 4, … 60 seconds, the delay reset after a minute of health; one whose process is gone leaves a tombstone, which
/// answers "exited" for an hour, or until a scan finds an application of its name again. One timer on the agent's clock
/// sweeps the idle applications and the old tombstones.</para>
/// <para>The maps are guarded by one lock, held for lookups and changes only, never across a wait, a scan's listing or a log:
/// what it decides to log is written after it. An application's own state has its own lock.</para>
/// </remarks>
internal sealed class ZabbixDotNetApplicationRegistry : IAsyncDisposable
{
    /// <summary>How long an application goes unasked before its session stops; and how long a tombstone answers.</summary>
    internal static TimeSpan Unasked { get; } = TimeSpan.FromHours(1);

    /// <summary>The longest a discovery waits for its scan before answering no value: the probes go on for the next poll.</summary>
    internal static TimeSpan DiscoveryBudget { get; } = TimeSpan.FromSeconds(2);

    /// <summary>The first delay before a session reconnects.</summary>
    internal static TimeSpan FirstRetry { get; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest delay before a session reconnects.</summary>
    internal static TimeSpan LastRetry { get; } = TimeSpan.FromSeconds(60);

    /// <summary>How long a session runs before its next failure starts again from the first delay.</summary>
    internal static TimeSpan Healthy { get; } = TimeSpan.FromMinutes(1);

    /// <summary>How often the timer sweeps.</summary>
    internal static TimeSpan SweepPeriod { get; } = TimeSpan.FromMinutes(1);

    /// <summary>How young a port may be and still be probed again when its runtime hasn't loaded its entry assembly.</summary>
    internal static TimeSpan YoungPort { get; } = TimeSpan.FromMinutes(1);

    /// <summary>The most tombstones kept: the oldest go first.</summary>
    internal const int MaxTombstones = 100;

    /// <summary>The most probes at once.</summary>
    internal const int MaxProbes = 8;

    private readonly string _agent;
    private readonly ZabbixDotNetSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ILogger _listenerLogger;
    private readonly IZabbixDotNetEndpoints _endpoints;
    private readonly IZabbixDotNetProbe _probe;
    private readonly IZabbixDotNetSessionFactory _sessions;
    private readonly CancellationTokenSource _stopping = new();
    private readonly ITimer _sweep;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ZabbixDotNetApplication> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ZabbixDotNetApplication> _byEndpoint = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Skipped> _skipped = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Filtered> _filtered = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Tombstone> _tombstones = new(StringComparer.Ordinal);
    private readonly HashSet<string> _admitted = new(StringComparer.Ordinal);
    private readonly HashSet<string> _leftOut = new(StringComparer.Ordinal);
    private readonly HashSet<string> _probeWarned = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _unreadWarned = new(StringComparer.Ordinal);
    private readonly Dictionary<CancellationTokenSource, Task> _loops = [];
    private Task<ZabbixDotNetScanOutcome>? _scan;
    private long _lastScan;
    private bool _scanned;
    private long _scanFailures;
    private bool _disposed;

    /// <summary>A registry of the applications an agent reads.</summary>
    /// <param name="agent">The agent's name, for its events.</param>
    /// <param name="settings">The options.</param>
    /// <param name="own">The agent's own process, already named.</param>
    /// <param name="time">The agent's clock.</param>
    /// <param name="loggers">Where it logs.</param>
    /// <param name="endpoints">The scan for ports.</param>
    /// <param name="probe">The probe of a port.</param>
    /// <param name="sessions">What runs a session.</param>
    public ZabbixDotNetApplicationRegistry(string agent, ZabbixDotNetSettings settings, ZabbixDotNetApplication own, TimeProvider time, ILoggerFactory loggers,
        IZabbixDotNetEndpoints endpoints, IZabbixDotNetProbe probe, IZabbixDotNetSessionFactory sessions)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(loggers);
        _agent = agent;
        _settings = settings;
        Own = own;
        _time = time;
        _logger = loggers.CreateLogger<ZabbixDotNetApplicationRegistry>();
        _listenerLogger = loggers.CreateLogger<ZabbixMeterListener>();
        _endpoints = endpoints;
        _probe = probe;
        _sessions = sessions;
        _byName[own.Name] = own;
        _sweep = time.CreateTimer(static state => (state as ZabbixDotNetApplicationRegistry)?.Sweep(), this, SweepPeriod, SweepPeriod);
    }

    /// <summary>The agent's own process.</summary>
    public ZabbixDotNetApplication Own { get; }

    /// <summary>The options.</summary>
    public ZabbixDotNetSettings Settings => _settings;

    /// <summary>Whether the agent answers for its own process: the filter by name applies to it too.</summary>
    public bool OwnAdmitted => ZabbixDotNetNaming.Admits(_settings.Applications, Own.Name);

    /// <summary>
    /// The applications <c>dotnet.app.discovery</c> lists, after a scan: the agent's own and at most <c>MaxApplications</c>
    /// others, by name; no value when the scan's probes outlast the budget, and why not when the directory can't be listed.
    /// </summary>
    /// <param name="cancellationToken">The check's deadline.</param>
    /// <returns>The outcome.</returns>
    public Task<ZabbixDotNetDiscovery> DiscoverAsync(CancellationToken cancellationToken) => ListAsync(force: true, cancellationToken);

    /// <summary>
    /// The applications <c>dotnet.app.get</c> lists: those <c>dotnet.app.discovery</c> would, after a scan at most once an
    /// interval, as a key that names an unknown application has; no value when the scan's probes outlast the budget, and why
    /// not when the directory can't be listed.
    /// </summary>
    /// <param name="cancellationToken">The check's deadline.</param>
    /// <returns>The outcome.</returns>
    public Task<ZabbixDotNetDiscovery> ListAsync(CancellationToken cancellationToken) => ListAsync(force: false, cancellationToken);

    private async Task<ZabbixDotNetDiscovery> ListAsync(bool force, CancellationToken cancellationToken)
    {
        Task<ZabbixDotNetScanOutcome> scan = ScanningAsync(force);
        ZabbixDotNetScanOutcome outcome;
        try
        {
            outcome = await scan.WaitAsync(DiscoveryBudget, _time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return new ZabbixDotNetDiscovery(null, null);                               // the probes go on, for the next poll
        }
        if (outcome.Failure is { } failure) return new ZabbixDotNetDiscovery(null, failure);
        lock (_gate)
        {
            List<ZabbixDotNetApplication> listed = [.. _byName.Values.Where(app => app.IsOwn ? OwnAdmitted : _admitted.Contains(app.Name))];
            return new ZabbixDotNetDiscovery([.. listed.OrderBy(app => app.Name, StringComparer.Ordinal)], null);
        }
    }

    /// <summary>
    /// The application a key names: the agent's own for an empty name; for a name no application holds, a tombstone's
    /// included, a scan first, at most once an interval, and then the application, its tombstone, that the filter by name
    /// leaves it out, or the names the agent sees. A tombstone answers while the scan outlasts the budget.
    /// </summary>
    /// <param name="name">The key's application parameter.</param>
    /// <param name="cancellationToken">The check's deadline.</param>
    /// <returns>What the name finds.</returns>
    public async Task<ZabbixDotNetLookup> FindAsync(string name, CancellationToken cancellationToken)
    {
        if (name.Length == 0) return OwnAdmitted ? new ZabbixDotNetLookup(Own, null, null, null) : new ZabbixDotNetLookup(null, null, null, Names());
        ZabbixDotNetLookup found = Look(name);
        // A tombstone's name is looked for too: an application that exited may have started again, as a new process.
        if (found.Application is not null || found.FilteredOut) return found;
        Task<ZabbixDotNetScanOutcome> scan = ScanningAsync(force: false);
        try
        {
            await scan.WaitAsync(DiscoveryBudget, _time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return found with { Pending = true };
        }
        return Look(name);
    }

    /// <summary>
    /// Whether an application of <paramref name="name"/> runs on the host, whether or not the agent reads it (past
    /// <c>MaxApplications</c>, or left out by the filter by name, too): an empty name is the agent's own process, which runs;
    /// a name no application holds, a tombstone's included, is looked for by a scan first, at most once an interval, and a
    /// tombstone's has exited unless the scan finds an application of that name again. An application without a session,
    /// whose exit no stream ends, is asked at its port: a Unix socket a crashed process left behind refuses, and a scan keeps
    /// listing it.
    /// </summary>
    /// <param name="name">The key's application parameter.</param>
    /// <param name="cancellationToken">The check's deadline.</param>
    /// <returns>
    /// Whether it runs; <see langword="null"/> while the scan's probes outlast the budget for a name the agent knows nothing
    /// of, where a tombstone answers <see langword="false"/>.
    /// </returns>
    public async Task<bool?> IsRunningAsync(string name, CancellationToken cancellationToken)
    {
        if (name.Length == 0) return true;
        ZabbixDotNetApplication? known;
        List<Filtered> filtered;
        bool exited;
        lock (_gate)
        {
            known = _byName.GetValueOrDefault(name);
            filtered = FilteredLocked(name);
            exited = _tombstones.ContainsKey(name);
        }
        if (known is null && filtered.Count == 0)
        {
            // A tombstone's name is looked for too: an application that exited may have started again, as a new process.
            Task<ZabbixDotNetScanOutcome> scan = ScanningAsync(force: false);
            try
            {
                await scan.WaitAsync(DiscoveryBudget, _time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return exited ? false : null;
            }
            lock (_gate)
            {
                if (_byName.ContainsKey(name)) return true;
                filtered = FilteredLocked(name);
            }
        }
        if (known is null) return await AnyFilteredRunsAsync(filtered, cancellationToken).ConfigureAwait(false);
        if (known.IsOwn || known.Loop is not null || known.Endpoint is not { } endpoint) return true;
        if (await _probe.CheckAsync(endpoint, known.Info.RuntimeCookie, cancellationToken).ConfigureAwait(false) != ZabbixDotNetLiveness.Exited) return true;
        List<Action> logs = [];
        lock (_gate)
        {
            // A session started meanwhile ends with the process and leaves the tombstone itself.
            if (_byName.TryGetValue(name, out ZabbixDotNetApplication? live) && ReferenceEquals(live, known) && live.Loop is null) ExitedLocked(live, _time.GetUtcNow(), logs);
        }
        Write(logs);
        return false;
    }

    // The processes of a name the filter leaves out have no session, so each is asked at its port, as an application without
    // one is; one that has exited is forgotten, its port still skipped.
    private async Task<bool> AnyFilteredRunsAsync(List<Filtered> filtered, CancellationToken cancellationToken)
    {
        foreach (Filtered process in filtered)
        {
            if (await _probe.CheckAsync(process.Endpoint, process.Cookie, cancellationToken).ConfigureAwait(false) != ZabbixDotNetLiveness.Exited) return true;
            lock (_gate)
            {
                if (_filtered.TryGetValue(process.Endpoint.Identity, out Filtered? held) && ReferenceEquals(held, process)) _filtered.Remove(process.Endpoint.Identity);
            }
        }
        return false;
    }

    /// <summary>Notes that a key named <paramref name="application"/> now, and starts its session or its listener when none runs.</summary>
    /// <param name="application">The application.</param>
    public void Touch(ZabbixDotNetApplication application)
    {
        ArgumentNullException.ThrowIfNull(application);
        application.Asked(_time.GetTimestamp());
        if (Volatile.Read(ref _disposed)) return;
        if (application.IsOwn)
        {
            if (application.TryListen(() => new ZabbixDotNetInProcessSource(_agent, _settings, _time, _listenerLogger)))
                DotNetLog.DotNetApplicationAttached(_logger, _agent, application.Name, application.ProcessId, application.Info.RuntimeVersion, "own process, in-process");
            return;
        }
        CancellationTokenSource stopping;
        lock (_gate)
        {
            if (application.Loop is not null || !_byName.TryGetValue(application.Name, out ZabbixDotNetApplication? live) || !ReferenceEquals(live, application)) return;
            stopping = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
            application.Stopping = stopping;
            application.Loop = Task.CompletedTask;                                       // claimed: the loop starts outside the lock
        }
        Task loop = RunAsync(application, stopping);
        lock (_gate)
        {
            // The loop may have ended already (its end clears Stopping and disposes stopping): only a loop that still owns its
            // stopping is recorded, so no ended loop's disposed source stays a key. A sweep only cancels a loop, whose end
            // releases the application.
            if (ReferenceEquals(application.Stopping, stopping))
            {
                application.Loop = loop;
                _loops[stopping] = loop;
            }
        }
    }

    /// <summary>Stops every session and the own listener: each session's stop within its deadline.</summary>
    /// <returns>A task that completes when every loop has ended.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, true)) return;
        await _sweep.DisposeAsync().ConfigureAwait(false);
        await _stopping.CancelAsync().ConfigureAwait(false);
        Task[] loops;
        lock (_gate) loops = [.. _loops.Values];
        await Task.WhenAll(loops).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Own.StopListening()?.Dispose();
        Task? scan;
        lock (_gate) scan = _scan;
        if (scan is not null) await ((Task)scan).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stopping.Dispose();
    }

    // The names an unknown name's answer lists: the applications the agent answers for.
    private List<string> Names()
    {
        lock (_gate)
            return [.. _byName.Values.Where(app => app.IsOwn ? OwnAdmitted : _admitted.Contains(app.Name)).Select(app => app.Name).Order(StringComparer.Ordinal)];
    }

    private ZabbixDotNetLookup Look(string name)
    {
        lock (_gate)
        {
            if (_byName.TryGetValue(name, out ZabbixDotNetApplication? application))
            {
                if (application.IsOwn) return OwnAdmitted ? new ZabbixDotNetLookup(application, null, null, null) : new ZabbixDotNetLookup(null, null, null, null) { FilteredOut = true };
                if (_admitted.Contains(name)) return new ZabbixDotNetLookup(application, null, null, null);
                return new ZabbixDotNetLookup(null, null, _settings.MaxApplications, NamesLocked());
            }
            if (FilteredLocked(name).Count > 0) return new ZabbixDotNetLookup(null, null, null, null) { FilteredOut = true };
            return _tombstones.TryGetValue(name, out Tombstone? exited)
                ? new ZabbixDotNetLookup(null, exited, null, null)
                : new ZabbixDotNetLookup(null, null, null, NamesLocked());
        }
    }

    // The processes the filter by name left out under this name: a few at most, one per port of that name.
    private List<Filtered> FilteredLocked(string name) => [.. _filtered.Values.Where(process => process.Name == name)];

    private List<string> NamesLocked()
        => [.. _byName.Values.Where(app => app.IsOwn ? OwnAdmitted : _admitted.Contains(app.Name)).Select(app => app.Name).Order(StringComparer.Ordinal)];

    // The scan running, or a new one: forced for discovery; for an unknown name only when none ran this interval. It's decided
    // under the lock and runs after it, since listing the ports is I/O.
    private Task<ZabbixDotNetScanOutcome> ScanningAsync(bool force)
    {
        TaskCompletionSource<ZabbixDotNetScanOutcome> started;
        CancellationToken stopping;
        lock (_gate)
        {
            if (_scan is { IsCompleted: false } running) return running;
            if (!force && _scan is { } last && _scanned && _time.GetElapsedTime(_lastScan) < _settings.Interval) return last;
            _lastScan = _time.GetTimestamp();
            _scanned = true;
            stopping = _stopping.Token;
            started = new TaskCompletionSource<ZabbixDotNetScanOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            _scan = started.Task;
        }
        _ = ScanIntoAsync(started, stopping);                                           // never fails: its outcome is the published task's
        return started.Task;
    }

    // A scan the lock decided on: it runs on the caller's thread up to its first wait, and its outcome, a failure included, is
    // the task the lock published, which disposal awaits.
    private async Task ScanIntoAsync(TaskCompletionSource<ZabbixDotNetScanOutcome> started, CancellationToken stopping)
    {
        Task<ZabbixDotNetScanOutcome> scan = ScanAsync(stopping);
        await ((Task)scan).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        started.TrySetFromTask(scan);
    }

    // Writes what was decided under the lock, after it, so no key waits on a logging provider.
    private static void Write(List<Action> logs)
    {
        foreach (Action log in logs) log();
        logs.Clear();
    }

    private async Task<ZabbixDotNetScanOutcome> ScanAsync(CancellationToken stopping)
    {
        IReadOnlyList<ZabbixDotNetEndpoint> endpoints;
        try
        {
            endpoints = _endpoints.Scan();
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            if (ZabbixLogSampling.IsPowerOfTen(Interlocked.Increment(ref _scanFailures))) DotNetLog.DotNetScanFailed(_logger, _agent, _endpoints.Directory, unreadable);
            return new ZabbixDotNetScanOutcome($"The agent can't list the diagnostics ports in {_endpoints.Directory}: {unreadable.Message}");
        }
        DotNetLog.DotNetEndpointsScanned(_logger, _agent, endpoints.Count, _endpoints.Directory);
        DateTimeOffset now = _time.GetUtcNow();
        List<ZabbixDotNetEndpoint> probing = [];
        List<Action> logs = [];
        lock (_gate)
        {
            HashSet<string> present = [.. endpoints.Select(endpoint => endpoint.Identity)];
            foreach (ZabbixDotNetApplication gone in _byEndpoint.Values.Where(app => !present.Contains(app.Endpoint?.Identity ?? string.Empty) && app.Loop is null).ToList())
                ExitedLocked(gone, now, logs);
            // A port that's gone takes what the agent noted of it along, so nothing grows with every process the host ran.
            foreach (string identity in _skipped.Keys.Where(identity => !present.Contains(identity)).ToList()) _skipped.Remove(identity);
            foreach (string identity in _filtered.Keys.Where(identity => !present.Contains(identity)).ToList()) _filtered.Remove(identity);
            _probeWarned.RemoveWhere(identity => !present.Contains(identity));
            foreach (ZabbixDotNetEndpoint endpoint in endpoints)
            {
                if (_byEndpoint.ContainsKey(endpoint.Identity)) continue;
                if (_skipped.TryGetValue(endpoint.Identity, out Skipped? skipped) && (skipped.RetryAt is not { } retry || retry > now)) continue;
                probing.Add(endpoint);
            }
        }
        Write(logs);
        var probed = new ConcurrentBag<(ZabbixDotNetEndpoint Endpoint, ZabbixDotNetProbeResult? Result, Exception? Failure)>();
        try
        {
            await Parallel.ForEachAsync(probing, new ParallelOptions { MaxDegreeOfParallelism = MaxProbes, CancellationToken = stopping }, async (endpoint, token) =>
            {
                try
                {
                    probed.Add((endpoint, await _probe.ProbeAsync(endpoint, token).ConfigureAwait(false), null));
                }
                catch (Exception failure) when (!(failure is OperationCanceledException && token.IsCancellationRequested) && failure is not OutOfMemoryException)
                {
                    probed.Add((endpoint, null, failure));
                }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            return new ZabbixDotNetScanOutcome(null);                                    // the agent stops
        }
        lock (_gate)
        {
            DateTimeOffset at = _time.GetUtcNow();
            // The oldest of several processes with one name keeps the bare name.
            foreach ((ZabbixDotNetEndpoint endpoint, ZabbixDotNetProbeResult? result, Exception? failure) in probed.OrderBy(entry => entry.Endpoint.Created ?? DateTimeOffset.MaxValue))
            {
                if (result is null) Failed(endpoint, failure, at, logs);
                else Admit(endpoint, result, at, logs);
            }
            Admission(logs);
        }
        Write(logs);
        return new ZabbixDotNetScanOutcome(null);
    }

    // A probe that failed: before .NET 6, or not answering; asked again at later scans, less often each time.
    private void Failed(ZabbixDotNetEndpoint endpoint, Exception? failure, DateTimeOffset now, List<Action> logs)
    {
        if (failure is ZabbixDotNetIpcException { IsUnknownCommand: true })
        {
            _skipped[endpoint.Identity] = new Skipped(null, 0);
            Skip(logs, endpoint, "its runtime is older than .NET 6");
            return;
        }
        int failures = (_skipped.TryGetValue(endpoint.Identity, out Skipped? earlier) ? earlier.Failures : 0) + 1;
        TimeSpan wait = TimeSpan.FromTicks(Math.Min(Unasked.Ticks, _settings.Interval.Ticks * (1L << Math.Min(failures - 1, 16))));
        _skipped[endpoint.Identity] = new Skipped(now + wait, failures);
        if (!_probeWarned.Add(endpoint.Identity)) return;
        // A port that refuses is the file a process that ended left behind, common in a busy temporary directory: no warning.
        // One the agent's account may not open (EACCES) is another account's process's.
        if (failure is SocketException { SocketErrorCode: SocketError.AccessDenied }) Skip(logs, endpoint, "the agent's account has no access to its port");
        else if (failure is SocketException) Skip(logs, endpoint, "its port refuses connections, a port a process that ended left behind");
        else if (failure is ZabbixDotNetIpcException { PeerProcessId: { } holder }) logs.Add(() => DotNetLog.DotNetPortHeldByAnother(_logger, _agent, endpoint.ProcessId, holder));
        else
        {
            Exception unanswered = failure ?? new TimeoutException("The probe gave no answer.");
            logs.Add(() => DotNetLog.DotNetProbeFailed(_logger, _agent, endpoint.ProcessId, unanswered));
        }
    }

    private void Skip(List<Action> logs, ZabbixDotNetEndpoint endpoint, string reason) => logs.Add(() => DotNetLog.DotNetProcessSkipped(_logger, _agent, endpoint.ProcessId, reason));

    // A probe that answered: the process's name, unless it answers for another process or isn't ready to be named.
    private void Admit(ZabbixDotNetEndpoint endpoint, ZabbixDotNetProbeResult result, DateTimeOffset now, List<Action> logs)
    {
        ZabbixDotNetProcessInfo info = result.Info;
        if (info.ProcessId != endpoint.ProcessId)
        {
            _skipped[endpoint.Identity] = new Skipped(null, 0);
            Skip(logs, endpoint, "its port answers for another process");
            return;
        }
        if (info.RuntimeMajor is > 0 and < 6)
        {
            _skipped[endpoint.Identity] = new Skipped(null, 0);
            Skip(logs, endpoint, "its runtime is older than .NET 6");
            return;
        }
        if (result.EnvironmentFailure is { } unread && _probeWarned.Add(endpoint.Identity)) logs.Add(() => DotNetLog.DotNetProbeFailed(_logger, _agent, endpoint.ProcessId, unread));
        // A runtime asked at its very start may not have loaded its entry assembly: a young port is asked again rather than
        // named after its program for its whole life.
        if (info.EntryAssembly.Length == 0 && ZabbixDotNetNaming.Usable(result.ServiceName.Value) is null && endpoint.Created is { } created && now - created < YoungPort)
        {
            _skipped[endpoint.Identity] = new Skipped(now, 0);
            Skip(logs, endpoint, "its runtime hasn't loaded its entry assembly yet");
            return;
        }
        (string chosen, string? serviceName, bool unusable) = ZabbixDotNetNaming.Choose(result.ServiceName, info.EntryAssembly, info.CommandLine, endpoint.ProcessId);
        if (!ZabbixDotNetNaming.Admits(_settings.Applications, chosen))
        {
            _skipped[endpoint.Identity] = new Skipped(null, 0);
            // Kept by its name, so dotnet.app.running answers for it as for any application on the host, and its other keys
            // say why the agent doesn't read it.
            _filtered[endpoint.Identity] = new Filtered(chosen, endpoint, info.RuntimeCookie);
            Skip(logs, endpoint, "the agent's filter by name leaves it out");
            return;
        }
        string name = chosen;
        if (_byName.ContainsKey(name))
        {
            name = ZabbixDotNetNaming.WithProcessId(chosen, endpoint.ProcessId);
            for (int n = 2; _byName.ContainsKey(name); n++) name = ZabbixDotNetNaming.WithProcessId(chosen, endpoint.ProcessId) + "." + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            logs.Add(() => DotNetLog.DotNetApplicationNameTaken(_logger, _agent, chosen, endpoint.ProcessId, name));
        }
        if (unusable) logs.Add(() => DotNetLog.DotNetServiceNameUnusable(_logger, _agent, endpoint.ProcessId, name));
        var application = new ZabbixDotNetApplication(name, info, serviceName, endpoint, endpoint.Created);
        _byName[name] = application;
        _byEndpoint[endpoint.Identity] = application;
        _tombstones.Remove(name);
        _skipped.Remove(endpoint.Identity);
    }

    // At most MaxApplications attached ones: those with a session first, then the oldest; each left out is warned of once.
    private void Admission(List<Action> logs)
    {
        List<ZabbixDotNetApplication> ranked = [.. _byEndpoint.Values
            .OrderByDescending(app => app.Loop is not null)
            .ThenBy(app => app.StartTime ?? DateTimeOffset.MaxValue)
            .ThenBy(app => app.Name, StringComparer.Ordinal)];
        _admitted.Clear();
        foreach (ZabbixDotNetApplication app in ranked.Take(_settings.MaxApplications)) _admitted.Add(app.Name);
        foreach (ZabbixDotNetApplication app in ranked.Skip(_settings.MaxApplications))
            if (_leftOut.Add(app.Name)) logs.Add(() => DotNetLog.DotNetApplicationLimitReached(_logger, _agent, _settings.MaxApplications, app.Name, app.ProcessId));
    }

    // An application whose process is gone: out of the maps, and what was warned of it, a tombstone in its place, its session's
    // loop already ended.
    private void ExitedLocked(ZabbixDotNetApplication application, DateTimeOffset at, List<Action> logs)
    {
        if (!_byName.TryGetValue(application.Name, out ZabbixDotNetApplication? live) || !ReferenceEquals(live, application)) return;
        _byName.Remove(application.Name);
        if (application.Endpoint is { } endpoint) _byEndpoint.Remove(endpoint.Identity);
        _admitted.Remove(application.Name);
        _leftOut.Remove(application.Name);
        string warned = application.Name + "\0";
        foreach (string key in _unreadWarned.Keys)
        {
            if (key.StartsWith(warned, StringComparison.Ordinal)) _unreadWarned.TryRemove(key, out _);
        }
        _tombstones[application.Name] = new Tombstone(application.ProcessId, at);
        while (_tombstones.Count > MaxTombstones)
            _tombstones.Remove(_tombstones.MinBy(entry => entry.Value.At).Key);
        logs.Add(() => DotNetLog.DotNetApplicationDetached(_logger, _agent, application.Name, application.ProcessId, "its process exited"));
        Admission(logs);
    }

    // The session's loop: start it, read it until its stream ends, reconnect while the process answers, end with the process.
    private async Task RunAsync(ZabbixDotNetApplication application, CancellationTokenSource stopping)
    {
        try
        {
            await ReadAsync(application, stopping.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(application.Stopping, stopping))
                {
                    application.Stopping = null;
                    application.Loop = null;
                }
                _loops.Remove(stopping);
            }
            stopping.Dispose();
        }
    }

    private async Task ReadAsync(ZabbixDotNetApplication application, CancellationToken stop)
    {
        ZabbixDotNetEndpoint endpoint = application.Endpoint ?? throw new InvalidOperationException("The agent's own process is read in-process, without a session.");
        TimeSpan delay = FirstRetry;
        long failures = 0;
        bool attached = false;
        bool exited = false;
        while (!stop.IsCancellationRequested)
        {
            Task restart = application.RestartRequestedAsync();
            ZabbixDotNetSessionPlan plan = ZabbixDotNetSessionPlan.For(application.Info.RuntimeMajor, _settings, application.CountersForced);
            foreach (string meter in plan.Unread)
                if (_unreadWarned.TryAdd($"{application.Name}\0{meter}", 0)) DotNetLog.DotNetMeterPrefixUnsupported(_logger, _agent, application.Name, application.Info.RuntimeVersion, meter);
            var measures = new ZabbixDotNetMeasures(application.Name, _settings, _time, plan);
            application.Starting(plan, measures, reconnecting: failures > 0);
            long started = _time.GetTimestamp();
            Exception? failure = null;
            bool restarted = false;
            IZabbixDotNetSession? session = null;
            try
            {
                session = await _sessions.StartAsync(endpoint, plan, read => OnEvent(application, measures, read), stop).ConfigureAwait(false);
                application.Collecting();
                if (!attached)
                {
                    attached = true;
                    DotNetLog.DotNetApplicationAttached(_logger, _agent, application.Name, application.ProcessId, application.Info.RuntimeVersion, "diagnostics port");
                }
                var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using (stop.Register(static state => (state as TaskCompletionSource)?.TrySetResult(), stopped))
                    await Task.WhenAny(session.Completion, restart, stopped.Task).ConfigureAwait(false);
                if (session.Completion.IsCompleted) failure = session.Completion.Exception?.InnerException;
                else restarted = restart.IsCompleted;
            }
            catch (Exception broken) when (!(broken is OperationCanceledException && stop.IsCancellationRequested) && broken is not OutOfMemoryException)
            {
                failure = broken;
            }
            finally
            {
                if (session is not null) await EndAsync(application, session).ConfigureAwait(false);
            }
            if (stop.IsCancellationRequested) break;
            if (restarted)
            {
                delay = FirstRetry;
                continue;
            }
            // The stream ended, or the session didn't start: a process that's gone ends the loop, one that answers reconnects.
            ZabbixDotNetLiveness liveness;
            try
            {
                liveness = await _probe.CheckAsync(endpoint, application.Info.RuntimeCookie, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
            if (liveness == ZabbixDotNetLiveness.Exited)
            {
                exited = true;
                break;
            }
            if (_time.GetElapsedTime(started) >= Healthy) delay = FirstRetry;
            application.Reconnecting();
            if (ZabbixLogSampling.IsPowerOfTen(++failures))
                DotNetLog.DotNetSessionFailed(_logger, _agent, application.Name, application.ProcessId, delay.TotalSeconds, failure);
            try
            {
                await Task.Delay(delay, _time, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
            delay = TimeSpan.FromTicks(Math.Min(LastRetry.Ticks, delay.Ticks * 2));
        }
        application.Idle();
        if (exited)
        {
            List<Action> logs = [];
            lock (_gate) ExitedLocked(application, _time.GetUtcNow(), logs);
            Write(logs);
            return;
        }
        if (attached)
            DotNetLog.DotNetApplicationDetached(_logger, _agent, application.Name, application.ProcessId,
                Volatile.Read(ref _disposed) ? "the agent stopped" : "no key named it for an hour");
    }

    // A session's end: stopped in the application within its deadline, its stream closed, its lost events counted.
    private async Task EndAsync(ZabbixDotNetApplication application, IZabbixDotNetSession session)
    {
        await session.StopAsync().ConfigureAwait(false);
        await session.DisposeAsync().ConfigureAwait(false);
        if (session.EventsLost > 0) DotNetLog.DotNetEventsLost(_logger, _agent, application.Name, session.EventsLost);
    }

    // One event of a session, on its thread: the session's own reports, else the measures.
    private void OnEvent(ZabbixDotNetApplication application, ZabbixDotNetMeasures measures, ZabbixDotNetEvent read)
    {
        switch (read)
        {
            case ZabbixDotNetSessionRefused { Shared: true } refused:
                bool first = application.Shared(refused.Interval);
                // From .NET 9 the runtime's meter may not be among what the other tool reads: its counters are read too, by a
                // session that warns in its turn.
                if (application.Refused(_time.GetUtcNow(), forceCounters: application.Info.RuntimeMajor >= 9 && _settings.ReadsRuntime))
                {
                    application.Restart();
                    return;
                }
                if (first)
                    DotNetLog.DotNetMetricsSessionShared(_logger, _agent, application.Name, refused.Interval ?? "?", refused.MaxHistograms ?? "?", refused.MaxTimeSeries ?? "?");
                return;
            case ZabbixDotNetSessionRefused:
                // Another tool's unshared session holds the meters. From .NET 9 the runtime's counters stand in for its meter,
                // and, as beside a shared session's other settings, the agent asks again hourly, for when that tool has gone.
                measures.MetricsRefused();
                if (application.Refused(_time.GetUtcNow(), forceCounters: application.Info.RuntimeMajor >= 9 && _settings.ReadsRuntime))
                {
                    application.Restart();
                    return;
                }
                DotNetLog.DotNetMetricsSessionTaken(_logger, _agent, application.Name, application.Info.RuntimeVersion);
                return;
            case ZabbixDotNetLimitReached limit:
                if (application.LimitReached(limit.Histograms))
                    DotNetLog.DotNetRuntimeLimitReached(_logger, _agent, application.Name, limit.Histograms ? _settings.MaxHistograms : _settings.MaxTimeSeries,
                        limit.Histograms ? "histogram series" : "series", limit.Histograms ? "MaxHistograms" : "MaxTimeSeries");
                return;
            case ZabbixDotNetTargetError error:
                if (ZabbixLogSampling.IsPowerOfTen(application.Error())) DotNetLog.DotNetApplicationError(_logger, _agent, application.Name, error.Text);
                return;
        }
        foreach (ZabbixDotNetWarning warning in measures.Apply(read)) Warn(application, warning);
    }

    private void Warn(ZabbixDotNetApplication application, ZabbixDotNetWarning warning)
    {
        switch (warning.Kind)
        {
            case ZabbixDotNetWarningKind.KeyInvalid:
                DotNetLog.DotNetInstrumentKeyInvalid(_logger, _agent, warning.Instrument, application.Name);
                break;
            case ZabbixDotNetWarningKind.SeriesLimit:
                DotNetLog.DotNetSeriesLimitReached(_logger, _agent, warning.Instrument, application.Name, warning.Limit);
                break;
            case ZabbixDotNetWarningKind.KeyTaken:
                DotNetLog.DotNetInstrumentKeyTaken(_logger, _agent, warning.Instrument, warning.Meter, application.Name, warning.Other ?? string.Empty, warning.OtherMeter ?? string.Empty);
                break;
            case ZabbixDotNetWarningKind.MacrosClash:
                DotNetLog.DotNetMacrosClash(_logger, _agent, warning.Instrument, application.Name);
                break;
            case ZabbixDotNetWarningKind.SessionSeriesLimit:
                DotNetLog.DotNetSessionLimitReached(_logger, _agent, application.Name, warning.Limit, "series");
                break;
            case ZabbixDotNetWarningKind.InstrumentLimit:
                DotNetLog.DotNetSessionLimitReached(_logger, _agent, application.Name, warning.Limit, "instruments");
                break;
            case ZabbixDotNetWarningKind.CounterLimit:
                DotNetLog.DotNetSessionLimitReached(_logger, _agent, application.Name, warning.Limit, "event counters");
                break;
        }
    }

    /// <summary>Logs that an instrument's tags don't make distinct discovery macros, once per application and instrument.</summary>
    /// <param name="application">The application.</param>
    /// <param name="instrument">The instrument.</param>
    public void MacrosClash(ZabbixDotNetApplication application, string instrument)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (_unreadWarned.TryAdd($"{application.Name}\0macros\0{instrument}", 0)) Warn(application, new ZabbixDotNetWarning(ZabbixDotNetWarningKind.MacrosClash, instrument, string.Empty, null, null, 0));
    }

    // The timer's sweep: sessions no key asked for in an hour stop, a shared session tries its own settings again hourly, and
    // tombstones older than an hour go.
    // The timer's callback: whatever fails is logged here, since a callback that throws on a timer's thread ends the process.
    private void Sweep()
    {
        if (Volatile.Read(ref _disposed)) return;
        try
        {
            SweepOnce();
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            try
            {
                DotNetLog.DotNetSweepFailed(_logger, _agent, failure);
            }
            catch (AggregateException)
            {
                // A logging provider failed as well (the logger hands its providers' failures on together): nothing is left
                // to tell it to.
            }
        }
    }

    private void SweepOnce()
    {
        DateTimeOffset now = _time.GetUtcNow();
        List<ZabbixDotNetInProcessSource> idleListeners = [];
        List<CancellationTokenSource> idleSessions = [];
        lock (_gate)
        {
            foreach (ZabbixDotNetApplication app in _byName.Values)
            {
                bool unasked = _time.GetElapsedTime(app.LastAsked) >= Unasked;
                if (app.IsOwn)
                {
                    if (unasked && app.StopListening() is { } listener) idleListeners.Add(listener);
                    continue;
                }
                if (app.Loop is null) continue;
                if (unasked)
                {
                    // Cancelled only: the loop's own end releases the application once its stop is answered, so a key meanwhile
                    // starts no session beside it, and its end can't idle the session after it.
                    if (app.Stopping is { } stopping) idleSessions.Add(stopping);
                    continue;
                }
                if (app.RetryDue(now, Unasked)) app.Restart();
            }
            foreach (string old in _tombstones.Where(entry => now - entry.Value.At >= Unasked).Select(entry => entry.Key).ToList()) _tombstones.Remove(old);
            foreach (CancellationTokenSource ended in _loops.Where(loop => loop.Value.IsCompleted).Select(loop => loop.Key).ToList()) _loops.Remove(ended);
        }
        foreach (CancellationTokenSource stopping in idleSessions)
        {
            try
            {
                stopping.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The loop ended on its own since the sweep looked: there is nothing left to stop.
            }
            catch (AggregateException)
            {
                // A callback registered on the loop's token threw: that is the cancelled code's own failure, and every other
                // callback ran, so the loop still sees its stop.
            }
        }
        foreach (ZabbixDotNetInProcessSource listener in idleListeners)
        {
            listener.Dispose();
            DotNetLog.DotNetApplicationDetached(_logger, _agent, Own.Name, Own.ProcessId, "no key named it for an hour");
        }
    }

    /// <summary>A port left out: until <see cref="RetryAt"/>, or for good when it's <see langword="null"/>.</summary>
    /// <param name="RetryAt">When it may be probed again.</param>
    /// <param name="Failures">How many probes in a row failed.</param>
    private sealed record Skipped(DateTimeOffset? RetryAt, int Failures);

    /// <summary>A process the filter by name leaves out: its name, its port and its runtime, to ask whether it still runs.</summary>
    /// <param name="Name">The name it would have.</param>
    /// <param name="Endpoint">Its port.</param>
    /// <param name="Cookie">Its runtime's instance.</param>
    private sealed record Filtered(string Name, ZabbixDotNetEndpoint Endpoint, Guid Cookie);
}

/// <summary>An exited application, which answers "exited" for an hour.</summary>
/// <param name="ProcessId">Its process id.</param>
/// <param name="At">When the agent saw it exit.</param>
internal sealed record Tombstone(int ProcessId, DateTimeOffset At);

/// <summary>A scan's outcome: nothing, or why the ports couldn't be listed.</summary>
/// <param name="Failure">Why the scan failed; <see langword="null"/> when it ran.</param>
internal sealed record ZabbixDotNetScanOutcome(string? Failure);

/// <summary>What discovery answers: the applications, no value while probes run, or why not.</summary>
/// <param name="Applications">The applications to list; <see langword="null"/> when there is no answer.</param>
/// <param name="Failure">Why the scan failed.</param>
internal sealed record ZabbixDotNetDiscovery(IReadOnlyList<ZabbixDotNetApplication>? Applications, string? Failure);

/// <summary>What a key's application name finds.</summary>
/// <param name="Application">The application.</param>
/// <param name="Exited">Its tombstone, when it exited within the hour.</param>
/// <param name="Limit">The limit it's past, when the agent knows it and doesn't read it.</param>
/// <param name="Names">The names the agent sees, when the name finds nothing.</param>
internal sealed record ZabbixDotNetLookup(ZabbixDotNetApplication? Application, Tombstone? Exited, int? Limit, IReadOnlyList<string>? Names)
{
    /// <summary>Whether a scan for the name was still running at the deadline.</summary>
    public bool Pending { get; init; }

    /// <summary>Whether an application of the name runs and the filter by name (<c>Applications</c>) leaves it out.</summary>
    public bool FilteredOut { get; init; }
}
