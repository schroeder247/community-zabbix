// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Threading.Channels;
using Community.Zabbix.DotNet;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// What the .NET applications tests share: settings from options, a registry over a fake scan, probe and sessions on a fake
/// clock, and the process facts a probe answers with.
/// </summary>
internal static class DotNetTesting
{
    /// <summary>A bounded wait for a signal the code under test gives.</summary>
    public static readonly TimeSpan Guard = TimeSpan.FromSeconds(20);

    /// <summary>
    /// A bounded wait for a child process to start or to exit: a failsafe for a child that hangs, not a measure of how fast
    /// one starts. A child's first start reads its shared framework from disk, and how long that takes depends on the disk,
    /// not on the code under test. On CI's two-core Windows runner the first test to start a .NET 8 child took 4.5 to 24.6 s
    /// in eighteen runs, and once found its child silent for the whole 20 s <see cref="Guard"/>, while the next test to start
    /// the same child took 2.4 to 3.0 s every time. The stages each start writes to the test's output show where it goes:
    /// there the first compile against a framework's assemblies takes 6 to 11 s (0.2 to 2.3 s on the other legs) and the
    /// first .NET 8 child's first line up to 4 s, both first reads of many files, and the runner's Defender has real-time
    /// and on-access protection off, so it is the disk, slower still when disk-bound tests run beside them. Two minutes
    /// leaves a cold disk that room without hiding a hang.
    /// </summary>
    public static readonly TimeSpan StartGuard = TimeSpan.FromMinutes(2);

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Settings from options as a test sets them, validated as the agent validates them.</summary>
    public static ZabbixDotNetSettings Settings(Action<ZabbixDotNetApplicationOptions>? configure = null)
    {
        var options = new ZabbixDotNetApplicationOptions();
        configure?.Invoke(options);
        ValidateOptionsResult result = new ZabbixDotNetApplicationOptionsValidator().Validate(null, options);
        Assert.False(result.Failed, result.FailureMessage);
        return new ZabbixDotNetSettings(options);
    }

    /// <summary>The facts a runtime of <paramref name="version"/> gives for process <paramref name="pid"/>.</summary>
    public static ZabbixDotNetProcessInfo Info(int pid, string version = "8.0.11", string entry = "Orders.Api", Guid? cookie = null, string commandLine = "/usr/bin/dotnet /app/Orders.Api.dll --secret=1")
        => new(pid, cookie ?? Guid.NewGuid(), commandLine, "Linux", "x64", entry, version + "+abcdef", "linux-x64");

    /// <summary>A port of process <paramref name="pid"/> in a fake temporary directory, created at <paramref name="created"/>.</summary>
    public static ZabbixDotNetEndpoint Endpoint(int pid, DateTimeOffset created, ulong key = 0)
        => new(pid, $"/tmp/dotnet-diagnostic-{pid}-{(key == 0 ? (ulong)pid * 7 : key)}-socket", key == 0 ? (ulong)pid * 7 : key, created, IsPipe: false);

    /// <summary>The agent's own process, named <paramref name="name"/>.</summary>
    public static ZabbixDotNetApplication Own(string name = "agent-self")
        => new(name, new ZabbixDotNetProcessInfo(Environment.ProcessId, Guid.Empty, "agent", "Linux", "x64", "Agent", "10.0.14", null), null, null, null);

    /// <summary>A clock at a fixed instant.</summary>
    public static FakeTimeProvider Clock() => new(new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero));

    /// <summary>A logger factory whose records a test reads, and that also logs to <paramref name="alsoLogTo"/> when given.</summary>
    public static (ILoggerFactory Loggers, FakeLogCollector Logs) Logging(ILoggerProvider? alsoLogTo = null)
    {
        var logs = new FakeLogCollector();
        ILoggerFactory loggers = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Debug).AddProvider(new FakeLoggerProvider(logs));
            if (alsoLogTo is not null) builder.AddProvider(alsoLogTo);
        });
        return (loggers, logs);
    }

    /// <summary>A JSON answer's root, its document released.</summary>
    public static System.Text.Json.JsonElement Json(string text)
    {
        using var document = System.Text.Json.JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    // A test names the event it asserts as a literal compared with the record's id (logged => logged.Id.Id == 8104), the form
    // DesignConformanceTests reads to know that every warning is asserted.

    /// <summary>The records <paramref name="which"/> picks.</summary>
    public static FakeLogRecord[] Events(this FakeLogCollector logs, Func<FakeLogRecord, bool> which) => [.. logs.GetSnapshot().Where(which)];

    /// <summary>Waits until a record <paramref name="which"/> picks is logged, within the guard.</summary>
    public static async Task<FakeLogRecord> EventAsync(this FakeLogCollector logs, Func<FakeLogRecord, bool> which)
    {
        using var waited = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        waited.CancelAfter(Guard);
        if (logs.GetSnapshot().FirstOrDefault(which) is { } logged) return logged;
        await foreach (FakeLogRecord record in logs.GetLogsAsync(waited.Token))
            if (which(record)) return record;
        throw new InvalidOperationException("the awaited event was never logged");
    }
}

/// <summary>A scan that returns what the test puts in it, or fails as the test says.</summary>
internal sealed class FakeEndpoints : IZabbixDotNetEndpoints
{
    private readonly Lock _gate = new();
    private readonly List<ZabbixDotNetEndpoint> _endpoints = [];

    public string Directory => "/tmp";

    public Exception? Failure { get; set; }

    public int Scans { get; private set; }

    public void Add(ZabbixDotNetEndpoint endpoint)
    {
        lock (_gate) _endpoints.Add(endpoint);
    }

    public void Remove(ZabbixDotNetEndpoint endpoint)
    {
        lock (_gate) _endpoints.Remove(endpoint);
    }

    public IReadOnlyList<ZabbixDotNetEndpoint> Scan()
    {
        lock (_gate)
        {
            Scans++;
            if (Failure is { } failure) throw failure;
            return [.. _endpoints];
        }
    }
}

/// <summary>A probe that answers what the test registered for each port, holds a port's answer when asked to, and tells liveness by a set.</summary>
internal sealed class FakeProbe : IZabbixDotNetProbe
{
    private readonly ConcurrentDictionary<string, Func<Task<ZabbixDotNetProbeResult>>> _answers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ZabbixDotNetLiveness> _liveness = new(StringComparer.Ordinal);

    public int Probes;

    public void Answer(ZabbixDotNetEndpoint endpoint, ZabbixDotNetProcessInfo info, string? serviceName = null)
        => _answers[endpoint.Identity] = () => Task.FromResult(new ZabbixDotNetProbeResult(info, new ZabbixDotNetServiceName(serviceName is not null, serviceName), null));

    public void Answer(ZabbixDotNetEndpoint endpoint, Func<Task<ZabbixDotNetProbeResult>> answer) => _answers[endpoint.Identity] = answer;

    public void Fail(ZabbixDotNetEndpoint endpoint, Exception failure) => _answers[endpoint.Identity] = () => Task.FromException<ZabbixDotNetProbeResult>(failure);

    public void Live(ZabbixDotNetEndpoint endpoint, ZabbixDotNetLiveness liveness) => _liveness[endpoint.Identity] = liveness;

    public Task<ZabbixDotNetProbeResult> ProbeAsync(ZabbixDotNetEndpoint endpoint, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Probes);
        return _answers.TryGetValue(endpoint.Identity, out Func<Task<ZabbixDotNetProbeResult>>? answer) ? answer() : Task.FromException<ZabbixDotNetProbeResult>(new IOException("no such port"));
    }

    public Task<ZabbixDotNetLiveness> CheckAsync(ZabbixDotNetEndpoint endpoint, Guid cookie, CancellationToken cancellationToken)
        => Task.FromResult(_liveness.GetValueOrDefault(endpoint.Identity, ZabbixDotNetLiveness.Alive));
}

/// <summary>
/// Sessions the test drives: each is announced on <see cref="Started"/> once the registry's loop watches it, so the
/// application's state is the running session's; the test pushes events and ends it.
/// </summary>
internal sealed class FakeSessions : IZabbixDotNetSessionFactory
{
    private readonly ConcurrentQueue<Exception> _failures = new();

    public Channel<FakeSession> Started { get; } = Channel.CreateUnbounded<FakeSession>();

    public ConcurrentBag<FakeSession> All { get; } = [];

    /// <summary>The next start fails with <paramref name="failure"/>.</summary>
    public void FailNext(Exception failure) => _failures.Enqueue(failure);

    /// <summary>Whether each session registers a callback on the loop's stop that throws, as a broken callback would.</summary>
    public bool StopCallbacksThrow { get; set; }

    public Task<IZabbixDotNetSession> StartAsync(ZabbixDotNetEndpoint endpoint, ZabbixDotNetSessionPlan plan, Action<ZabbixDotNetEvent> sink, CancellationToken cancellationToken)
    {
        if (_failures.TryDequeue(out Exception? failure)) return Task.FromException<IZabbixDotNetSession>(failure);
        var session = new FakeSession(endpoint, plan, sink, watched => Started.Writer.TryWrite(watched));
        if (StopCallbacksThrow) session.Registration = cancellationToken.Register(static () => throw new InvalidOperationException("a callback on the stop that throws"));
        All.Add(session);
        return Task.FromResult<IZabbixDotNetSession>(session);
    }

    /// <summary>The next session to start, within the guard.</summary>
    public async Task<FakeSession> NextAsync() => await Started.Reader.ReadAsync(DotNetTesting.Ct).AsTask().WaitAsync(DotNetTesting.Guard, DotNetTesting.Ct);
}

/// <summary>One fake session: its plan, its sink, and its end.</summary>
internal sealed class FakeSession(ZabbixDotNetEndpoint endpoint, ZabbixDotNetSessionPlan plan, Action<ZabbixDotNetEvent> sink, Action<FakeSession> watched) : IZabbixDotNetSession
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _watched;

    public ZabbixDotNetEndpoint Endpoint { get; } = endpoint;

    public ZabbixDotNetSessionPlan Plan { get; } = plan;

    // The loop reads it once it has marked the session collecting and waits on it: the moment the test may go on.
    public Task Completion
    {
        get
        {
            if (Interlocked.Exchange(ref _watched, 1) == 0) watched(this);
            return _completion.Task;
        }
    }

    public int EventsLost { get; set; }

    /// <summary>A callback the test registered on the loop's stop, released with the session.</summary>
    public CancellationTokenRegistration Registration { get; set; }

    /// <summary>Completes when the session was stopped and disposed.</summary>
    public Task Disposed => _stopped.Task;

    public void Push(params ZabbixDotNetEvent[] events)
    {
        foreach (ZabbixDotNetEvent value in events) sink(value);
    }

    /// <summary>The stream ends, as when the process exits; with a failure, as when it breaks.</summary>
    public void End(Exception? failure = null)
    {
        if (failure is null) _completion.TrySetResult();
        else _completion.TrySetException(failure);
    }

    /// <summary>What the stop waits for, as a runtime's answer to StopTracing: at once, unless the test holds it.</summary>
    public Task StopAnswered { get; set; } = Task.CompletedTask;

    public async Task StopAsync()
    {
        await StopAnswered;
        _completion.TrySetResult();
    }

    public async ValueTask DisposeAsync()
    {
        await Registration.DisposeAsync();
        _stopped.TrySetResult();
    }
}

/// <summary>
/// A registry and its keys over a fake scan, probe and sessions, on a fake clock: what the lifecycle and key tests drive. The
/// agent's own process is a fake one, never touched unless a test asks for it.
/// </summary>
internal sealed class DotNetHarness : IAsyncDisposable
{
    private DotNetHarness(ZabbixDotNetSettings settings, string own, ILoggerProvider? alsoLogTo)
    {
        (ILoggerFactory loggers, FakeLogCollector logs) = DotNetTesting.Logging(alsoLogTo);
        Loggers = loggers;
        Logs = logs;
        Registry = new ZabbixDotNetApplicationRegistry("web-01", settings, DotNetTesting.Own(own), Time, loggers, Endpoints, Probe, Sessions);
        Items = new ZabbixDotNetApplicationItems(Registry);
    }

    public WatchedClock Time { get; } = Watched();

    public FakeEndpoints Endpoints { get; } = new();

    public FakeProbe Probe { get; } = new();

    public FakeSessions Sessions { get; } = new();

    public ILoggerFactory Loggers { get; }

    public FakeLogCollector Logs { get; }

    public ZabbixDotNetApplicationRegistry Registry { get; }

    public ZabbixDotNetApplicationItems Items { get; }

    private static WatchedClock Watched()
    {
        var clock = new WatchedClock();
        clock.SetUtcNow(DotNetTesting.Clock().GetUtcNow());
        return clock;
    }

    public static DotNetHarness Create(Action<ZabbixDotNetApplicationOptions>? configure = null, string own = "agent-self", ILoggerProvider? alsoLogTo = null)
        => new(DotNetTesting.Settings(configure), own, alsoLogTo);

    /// <summary>A process with a port: its probe answers with its facts.</summary>
    public ZabbixDotNetEndpoint Process(int pid, string version = "8.0.11", string entry = "Orders.Api", string? serviceName = null, TimeSpan? age = null, Guid? cookie = null)
    {
        ZabbixDotNetEndpoint endpoint = DotNetTesting.Endpoint(pid, Time.GetUtcNow() - (age ?? TimeSpan.FromHours(1)));
        Probe.Answer(endpoint, DotNetTesting.Info(pid, version, entry, cookie), serviceName);
        Endpoints.Add(endpoint);
        return endpoint;
    }

    public async Task<ZabbixAgentAnswer> AskAsync(string key) => await Items.GetValueAsync(ZabbixItemKey.Parse(key), DotNetTesting.Ct);

    /// <summary>Asks <paramref name="key"/> and returns the session its first ask started.</summary>
    public async Task<FakeSession> AttachAsync(string key)
    {
        await AskAsync("dotnet.app.discovery");
        await AskAsync(key);
        return await Sessions.NextAsync();
    }

    /// <summary>The loop of the session that runs for <paramref name="application"/>: it ends once its session has stopped and the application is released.</summary>
    public async Task<Task> LoopAsync(string application)
        => (await Registry.FindAsync(application, DotNetTesting.Ct)).Application?.Loop ?? throw new InvalidOperationException($"No session runs for {application}.");

    public async ValueTask DisposeAsync()
    {
        await Items.DisposeAsync();
        Loggers.Dispose();
    }
}
