// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.Protocol;
using Community.Zabbix.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Polly;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Runs a Zabbix active agent: asks the server for its <c>active checks</c>, collects each item on its own delay, and
/// uploads the values as <c>agent data</c> through the store and the send loop.
/// </summary>
/// <remarks>
/// <para>
/// A refresh loop asks for the item list on its cadence; a list the server sends patches the check schedule, as upstream's
/// <c>add_check</c> does: an item it repeats unchanged keeps its next due instant and its check in flight, a new or changed
/// one is due at once, and one it leaves out is dropped. A refresh that fails, or that the server refuses, is asked again
/// through the agent's <see cref="ZabbixConnectionRole.Config"/> pipeline, from 2 to 60 seconds with jitter until the server
/// answers, as upstream's agent backs off (<c>active_checks.c</c>, <c>RETRY_INTERVAL_MIN</c> and <c>RETRY_INTERVAL_MAX</c>),
/// rather than at the next tick. The uploads go through its <see cref="ZabbixConnectionRole.Upload"/> pipeline; the heartbeat
/// has none. The schedule keeps the items on a due queue keyed by the instant on the injected <see cref="TimeProvider"/>
/// and schedules each by its <see cref="ZabbixItemDelay"/>, as upstream's <c>active_checks.c</c> does. The check loop hands
/// each due check to one of <see cref="ZabbixActiveAgentOptions.MaxConcurrentChecks"/> workers, and an item is queued again
/// from its own delay when its check ends, so a slow check holds up only itself, as upstream's agent 2 runs each item on its
/// own. A reply other than <c>success</c> keeps the batch and retries it, and <c>"upload":"disabled"</c> holds history until
/// a later reply says otherwise. A delay that does not parse makes the item not supported, and it is not scheduled.
/// </para>
/// <para>
/// The start makes no call (docs/adr/0020-start-without-the-server.md): the first <c>active checks</c> is the refresh loop's
/// first turn, on the same pipeline as every later one, so a server that is down or slow doesn't hold up the host's start.
/// <see cref="ZabbixActiveAgentOptions.WaitForServerAtStart"/> has <see cref="StartAsync"/> await the server's first answer
/// instead: an item list, or a refusal (a server that doesn't know the host yet has answered), after which the loop asks
/// again on its backoff. Until the first list the status says the agent is waiting for one, which its health check reports.
/// </para>
/// </remarks>
internal sealed class ZabbixActiveAgentDestination : IHostedLifecycleService, IAsyncDisposable, IDisposable
{
    private const string Disabled = "disabled";

    // The requests a destination makes, which name the pipelines' executions (their operation keys).
    private const string ActiveChecks = "active checks";
    private const string AgentData = "agent data";

    private readonly string _name;
    private readonly ZabbixActiveAgentOptions _options;
    private readonly ZabbixItemDictionary _handlers;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly IMeterFactory? _meters;
    private readonly ZabbixAgentTelemetry _telemetry;
    private readonly bool _ownsTelemetry;
    private readonly ZabbixWireTelemetry? _wire;
    private readonly ZabbixPipelines? _ownPipelines;                     // a destination built without its agent's pipelines builds its own
    private readonly ResiliencePipeline _config;
    private readonly ResiliencePipeline _upload;
    private readonly CancellationTokenSource _stoppingLoops = new();
    private readonly CancellationTokenSource _stoppingDrain = new();
    private readonly CancellationTokenSource _abandoningDrain = new();     // closes the drain window at once: disposal, or a host that gave up
    private ZabbixNodeLink? _link;
    private ZabbixExchangeCallback? _exchange;
    private ZabbixNotificationCallback? _notify;
    private ZabbixStore<ZabbixAgentDataItem>? _store;
    private FrozenDictionary<ulong, ZabbixItemAssignment> _assignments = FrozenDictionary<ulong, ZabbixItemAssignment>.Empty;
    private FrozenDictionary<string, ZabbixGlobalRegularExpression> _regularExpressions = FrozenDictionary<string, ZabbixGlobalRegularExpression>.Empty;
    private long _configRevision;
    private long _lastId;                                                               // the send loop's alone

    // The longest wait the check loop hands a timer at once: a day, far below a timer's limit (about 49.7 days).
    private static readonly TimeSpan s_longestWait = TimeSpan.FromDays(1);
    private int _uploadPaused;
    // The check schedule, all under _scheduling: the items held by id, the due queue of those waiting, the item whose check
    // runs by id (an item a list changed or dropped is still there until its check ends), the last paired reading of the
    // clocks, and the signal that wakes the check loop when the schedule changes.
    private readonly Lock _scheduling = new();
    private Dictionary<ulong, Scheduled> _scheduled = [];
    private readonly PriorityQueue<Scheduled, DateTimeOffset> _queue = new();
    private readonly Dictionary<ulong, Scheduled> _running = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DateTimeOffset _lastWall;
    private long _lastAt;
    private bool _clockRead;
    private Task _checking = Task.CompletedTask;
    private Task _refreshing = Task.CompletedTask;
    private Task _heartbeat = Task.CompletedTask;
    // How long a command's id is remembered, and its result offered: upstream's commands_hash keeps it an hour.
    private static readonly TimeSpan s_commandLife = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_commandSweep = TimeSpan.FromMinutes(1);

    // Commands are uncommon and the server repeats one until it has a result. A full queue therefore refuses new ids
    // for the next refresh instead of retaining an arbitrary reply. The byte cap counts the command strings still queued
    // or running; the channel's count cap bounds their fixed overhead, and the history cap bounds completed ids.
    internal const int CommandQueueCapacity = 64;
    internal const long CommandQueueBytes = 1024 * 1024;
    private const int CommandHistoryCapacity = 65_536;
    private const string InvalidCommand = "The command cannot be written as an item key.";
    private const string DeniedCommand = "This agent does not answer the key.";
    private const string OversizedCommand = "The command is too large for this agent's command queue.";

    private sealed record QueuedCommand(ulong Id, string? Command, bool Wait, TimeSpan Timeout, string? Error, long Bytes, bool Received);

    // The remote commands the refresh loop took and the command loop runs, and when each id was taken: the server repeats a
    // command until it has the result.
    private readonly Lock _commandsGate = new();
    private readonly Channel<QueuedCommand> _commands = Channel.CreateBounded<QueuedCommand>(new BoundedChannelOptions(CommandQueueCapacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
        SingleWriter = true,
    });
    private readonly Dictionary<ulong, long> _commandsTaken = [];
    private long _commandBytes;
    private Task _commanding = Task.CompletedTask;
    private Task _expiringCommands = Task.CompletedTask;
    private Task _draining = Task.CompletedTask;
    private bool _started;
    private bool _disposed;

    /// <summary>An active agent named <paramref name="name"/> with its session id, its host's meter factory and its <c>ServerActive</c> destination.</summary>
    /// <param name="name">The registration's name.</param>
    /// <param name="options">The agent's options.</param>
    /// <param name="handlers">The keys it can answer.</param>
    /// <param name="loggers">Where to log.</param>
    /// <param name="time">The clock, and through its <see cref="TimeProvider.LocalTimeZone"/> the zone delays are read in.</param>
    /// <param name="session">The session id; a new random one when <see langword="null"/>.</param>
    /// <param name="meters">The host's meter factory; the agent owns its meter when <see langword="null"/>.</param>
    /// <param name="destination">Which <c>ServerActive</c> destination this agent talks to.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="destination"/> is not one of the options' destinations.</exception>
    public ZabbixActiveAgentDestination(string name, ZabbixActiveAgentOptions options, ZabbixItemDictionary handlers, ILoggerFactory loggers, TimeProvider time, string? session, IMeterFactory? meters,
        int destination)
        : this(name, options, handlers, loggers, time, session, meters, destination, telemetry: null, wire: null, pipelines: null)
    {
    }

    /// <summary>An active agent named <paramref name="name"/> for one <c>ServerActive</c> destination, with a new random session id and its own meter.</summary>
    /// <param name="name">The registration's name.</param>
    /// <param name="options">The agent's options.</param>
    /// <param name="handlers">The keys it can answer.</param>
    /// <param name="loggers">Where to log.</param>
    /// <param name="time">The clock, and through its <see cref="TimeProvider.LocalTimeZone"/> the zone delays are read in.</param>
    /// <param name="destination">Which <c>ServerActive</c> destination this agent talks to.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="destination"/> is not one of the options' destinations.</exception>
    public ZabbixActiveAgentDestination(string name, ZabbixActiveAgentOptions options, ZabbixItemDictionary handlers, ILoggerFactory loggers, TimeProvider time, int destination)
        : this(name, options, handlers, loggers, time, session: null, meters: null, destination)
    {
    }

    /// <summary>An active agent named <paramref name="name"/> for the first <c>ServerActive</c> destination, with a new random session id and its own meter.</summary>
    /// <param name="name">The registration's name.</param>
    /// <param name="options">The agent's options.</param>
    /// <param name="handlers">The keys it can answer.</param>
    /// <param name="loggers">Where to log.</param>
    /// <param name="time">The clock, and through its <see cref="TimeProvider.LocalTimeZone"/> the zone delays are read in.</param>
    public ZabbixActiveAgentDestination(string name, ZabbixActiveAgentOptions options, ZabbixItemDictionary handlers, ILoggerFactory loggers, TimeProvider time)
        : this(name, options, handlers, loggers, time, session: null, meters: null, destination: 0)
    {
    }

    /// <summary>An active agent named <paramref name="name"/> that reports to the container's telemetry.</summary>
    /// <param name="name">The registration's name.</param>
    /// <param name="options">The agent's options.</param>
    /// <param name="handlers">The keys it can answer.</param>
    /// <param name="loggers">Where to log.</param>
    /// <param name="time">The clock.</param>
    /// <param name="session">The session id; a new random one when <see langword="null"/>.</param>
    /// <param name="meters">The host's meter factory; the agent owns its meter when <see langword="null"/> and no <paramref name="telemetry"/> is given.</param>
    /// <param name="destination">Which <c>ServerActive</c> destination this agent talks to.</param>
    /// <param name="telemetry">The agents' telemetry from the container; the agent owns one when <see langword="null"/>.</param>
    /// <param name="wire">The wire's telemetry from the container; the process-wide one when <see langword="null"/>.</param>
    /// <param name="pipelines">The agent's pipelines, whose instances for this destination it uses; its own, from the options, when <see langword="null"/>.</param>
    internal ZabbixActiveAgentDestination(string name, ZabbixActiveAgentOptions options, ZabbixItemDictionary handlers, ILoggerFactory loggers, TimeProvider time, string? session, IMeterFactory? meters,
        int destination, ZabbixAgentTelemetry? telemetry, ZabbixWireTelemetry? wire, ZabbixPipelines? pipelines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handlers);
        ArgumentNullException.ThrowIfNull(loggers);
        ArgumentNullException.ThrowIfNull(time);
        _name = name;
        _options = options;
        _handlers = handlers;
        _loggers = loggers;
        _logger = loggers.CreateLogger<ZabbixActiveAgentDestination>();
        _time = time;
        _meters = meters;
        _ownsTelemetry = telemetry is null;
        _telemetry = telemetry ?? new ZabbixAgentTelemetry(meters, time);
        _wire = wire;
        ZabbixServerActive serverActive = ZabbixServerActiveValidation.Parse(_options.ServerActive);
        ArgumentOutOfRangeException.ThrowIfNegative(destination);
        if (serverActive.Count > 0) ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(destination, serverActive.Count);
        DestinationIndex = destination;
        Destination = serverActive.Count > 0 ? serverActive[destination] : [];
        StoreName = serverActive.Count > 1 ? $"{name}[{string.Join(';', Destination)}]" : name;
        Session = session ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        Status = new ZabbixComponentStatus(StoreName, _telemetry);
        Status.ExpectConfiguration();                                                    // degraded until the first item list
        // Each destination has its own instances, named after it when the agent has several.
        ZabbixPipelines own = pipelines ?? (_ownPipelines = ZabbixPipelines.Create(typeof(ZabbixActiveAgent), name, options.Resilience, loggers, time,
            new ZabbixPipelineRole(ZabbixConnectionRole.Config, ZabbixRetryGates.Config), new ZabbixPipelineRole(ZabbixConnectionRole.Upload, ZabbixSendLoop.Gate)));
        string? key = serverActive.Count > 1 ? string.Join(';', Destination) : null;
        _config = own.Get(ZabbixConnectionRole.Config, key);
        _upload = own.Get(ZabbixConnectionRole.Upload, key);
    }

    /// <summary>The destination's HA nodes, in order (one <c>,</c>-separated element of <c>ServerActive</c>).</summary>
    public IReadOnlyList<ZabbixServerNode> Destination { get; }

    /// <summary>Which destination of <c>ServerActive</c> this is.</summary>
    internal int DestinationIndex { get; }

    /// <summary>The name its store and status carry: the agent's, or with several destinations the agent's and the destination's.</summary>
    internal string StoreName { get; }

    /// <summary>The registration's name.</summary>
    public string Name => _name;

    /// <summary>The link the item list, the uploads and the heartbeat share; <see langword="null"/> before start and after disposal.</summary>
    internal ZabbixNodeLink? Link => Volatile.Read(ref _link);

    /// <summary>The session the server de-duplicates values on.</summary>
    public string Session { get; }

    /// <summary>The items the server has assigned, by item id.</summary>
    public IReadOnlyDictionary<ulong, ZabbixItemAssignment> Assignments => Volatile.Read(ref _assignments);

    /// <summary>The global regular expressions the assigned items' keys name, by name.</summary>
    public IReadOnlyDictionary<string, ZabbixGlobalRegularExpression> GlobalRegularExpressions => Volatile.Read(ref _regularExpressions);

    /// <summary>Whether the server has paused history upload (<c>"upload":"disabled"</c>); values are held, not sent, meanwhile.</summary>
    public bool IsUploadPaused => Volatile.Read(ref _uploadPaused) != 0;

    /// <summary>What the agent is doing.</summary>
    public ZabbixComponentStatus Status { get; }

    // The store the agent's builder chose, in memory unless it chose one: this destination's own, named after it.
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The hybrid store owns the durable store it's given, and the destination disposes its store.")]
    private ZabbixStore<ZabbixAgentDataItem> CreateStore()
    {
        var policy = new ZabbixStorePolicy<ZabbixAgentDataItem>
        {
            Name = StoreName,
            MaxItems = _options.MaxItems ?? ZabbixStorePolicy<ZabbixAgentDataItem>.DefaultMaxItems,
            FullMode = _options.FullMode,
            MemoryBufferSize = _options.StoreMemoryBufferSize,
            MemoryBufferAge = _options.MemoryBufferAge,
            SizeOf = ZabbixAgentDataItem.SizeOf,
        };
        if (_options.StoreDirectory is not { } directory) return new ZabbixMemoryStore<ZabbixAgentDataItem>(policy, _loggers, _time, _meters);
        var files = new ZabbixAgentDataStore(directory, policy, _loggers, _time, _meters);
        return _options.StorageKind is ZabbixStoreKind.Hybrid ? new ZabbixHybridStore<ZabbixAgentDataItem>(files, _loggers, _time, _meters) : files;
    }

    /// <inheritdoc/>
    /// <remarks>Builds the store and the link, and makes no call: the first item list is the refresh loop's.</remarks>
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        _store = CreateStore();
        Status.Attach(_store);
        await _store.OpenAtStartAsync(cancellationToken).ConfigureAwait(false);
        ILogger wireLogger = _loggers.CreateLogger<ZabbixActiveAgentDestination>();
        // One address list for the item list, the uploads and the heartbeat, as upstream's active-checks thread has one
        // addrs vector: a redirect one of them follows is where the others go too.
        // The host owns the link (a certificate's key among it) and disposes it with itself.
        var link = new ZabbixNodeLink(Destination, _options.Connection, _time, wireLogger, _wire);
        Interlocked.Exchange(ref _link, link)?.Dispose();
        _exchange = link.Exchange(followRedirects: true);
        _notify = link.NotifyAsync;                                                      // answered only to redirect it
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Starts the loops and returns; the refresh loop's first turn asks for the item list. With
    /// <see cref="ZabbixActiveAgentOptions.WaitForServerAtStart"/> set, it first awaits the server's first answer on the
    /// <c>Config</c> pipeline, bounded by <paramref name="cancellationToken"/>: an item list is applied, a refusal is logged and
    /// asked again by the refresh loop from its first delay, and no answer at all (the pipeline giving up, or the token)
    /// throws what ended the wait. A second call does nothing: one agent runs one set of loops, and the first start's are
    /// the ones stopped.
    /// </remarks>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, true)) return;
        if (_store is null) await StartingAsync(cancellationToken).ConfigureAwait(false);
        Status.Started(_time.GetUtcNow());
        bool waited = _options.WaitForServerAtStart;
        ZabbixServerRefusedException? refused = null;
        if (waited)
        {
            // The caller asked for the old order: the server's first answer before the loops run. A refusal is an answer
            // (the server was reached, and a host it doesn't know yet may be created next), so it ends the wait as an
            // attempt that succeeded, and the refresh loop backs off from it. Only no answer is retried here, and neither the
            // token's cancellation nor the pipeline giving up is the loops' to swallow: either ends the start.
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stoppingLoops.Token);
            ZabbixActiveChecksResponse? response = await ZabbixPipelineExecution.ExecuteAsync(_config, ActiveChecks, async token =>
            {
                try
                {
                    return await AskAsync(token).ConfigureAwait(false);
                }
                catch (ZabbixServerRefusedException refusal)
                {
                    refused = refusal;                                                  // logged by the ask
                    return null;
                }
            }, linked.Token).ConfigureAwait(false);
            if (response is not null) Apply(response);
        }
        ZabbixStore<ZabbixAgentDataItem> store = _store ?? throw new System.Diagnostics.UnreachableException("StartingAsync builds the store.");
        _draining = ZabbixAgentLoop.PassAsync(_name, "send", Status, _logger,
            async stopping => await ZabbixSendLoop.RunAsync(store, DeliverAsync, new ZabbixSendLoopContext { Send = _options.Send, Time = _time, Logger = _logger, Progress = Status }, _upload, AgentData,
                stopping, _abandoningDrain.Token).ConfigureAwait(false),
            _stoppingDrain.Token);
        _refreshing = RefreshLoopAsync(askFirst: !waited || refused is not null, refused, _stoppingLoops.Token);
        _checking = ZabbixAgentLoop.PassAsync(_name, "checks", Status, _logger, CheckLoopAsync, _stoppingLoops.Token);   // a defect that ends it shows on the status
        _commanding = ZabbixAgentLoop.PassAsync(_name, "commands", Status, _logger, CommandLoopAsync, _stoppingLoops.Token);
        _expiringCommands = ExpireCommandsAsync(_stoppingLoops.Token);
        _heartbeat = _options.HeartbeatInterval > TimeSpan.Zero ? HeartbeatLoopAsync(_stoppingLoops.Token) : Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        await _stoppingLoops.CancelAsync().ConfigureAwait(false);                          // the checks (linked), the refresh and the heartbeat end
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (!_stoppingLoops.IsCancellationRequested) await StoppingAsync(cancellationToken).ConfigureAwait(false);
        foreach (Task loop in new[] { _checking, _refreshing, _heartbeat, _commanding, _expiringCommands })
        {
            try { await loop.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (_stoppingLoops.IsCancellationRequested || cancellationToken.IsCancellationRequested) { /* stopped */ }
        }
        // Nothing more is collected: stopping the send loop starts its drain window, in which it delivers what the store holds.
        _store?.Complete();
        await _stoppingDrain.CancelAsync().ConfigureAwait(false);
        try { await _draining.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await _abandoningDrain.CancelAsync().ConfigureAwait(false);                  // the host gave up waiting: so does the drain
        }
    }

    /// <inheritdoc/>
    /// <remarks>The drain ends before the store it reads is disposed; a drain still running is told to stop at once.</remarks>
    public async Task StoppedAsync(CancellationToken cancellationToken)
    {
        if (!_draining.IsCompleted)
        {
            await _stoppingDrain.CancelAsync().ConfigureAwait(false);
            await _abandoningDrain.CancelAsync().ConfigureAwait(false);
        }
        await _draining.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);            // faults were logged where they happened
        if (_store is not null) await _store.DisposeAsync().ConfigureAwait(false);
        _store = null;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, true)) return;
        await _stoppingLoops.CancelAsync().ConfigureAwait(false);
        await _stoppingDrain.CancelAsync().ConfigureAwait(false);
        await _abandoningDrain.CancelAsync().ConfigureAwait(false);
        // The checks and the drain end before the store and the link they use are disposed. Disposal is not a stop: the
        // drain window is closed at once, and a batch in flight goes back to the store. Faults were logged where they happened.
        foreach (Task loop in new[] { _checking, _refreshing, _heartbeat, _commanding, _expiringCommands, _draining }) await loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_store is not null) await _store.DisposeAsync().ConfigureAwait(false);
        Interlocked.Exchange(ref _link, null)?.Dispose();
        if (_ownPipelines is not null) await _ownPipelines.DisposeAsync().ConfigureAwait(false);
        _stoppingLoops.Dispose();
        _stoppingDrain.Dispose();
        _abandoningDrain.Dispose();
        if (_ownsTelemetry) _telemetry.Dispose();
    }

    /// <summary>The synchronous form, for a container disposed synchronously.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true)) return;
        _stoppingLoops.Cancel();
        _stoppingDrain.Cancel();
        _abandoningDrain.Cancel();
        // Started, not awaited: a memory store's disposal completes at once, and a durable store's last commit ends on its own loop.
        if (_store is { } store)
        {
            ValueTask closing = store.DisposeAsync();
            if (!closing.IsCompletedSuccessfully) _ = closing.AsTask();
        }
        Interlocked.Exchange(ref _link, null)?.Dispose();
        _ownPipelines?.Dispose();
        _stoppingLoops.Dispose();
        _stoppingDrain.Dispose();
        _abandoningDrain.Dispose();
        if (_ownsTelemetry) _telemetry.Dispose();
    }

    // ----- the item list ---------------------------------------------------------------------------------------

    // The refresh loop. Its first turn is the first item list unless the start already has it: at once, or, after a refusal
    // the waiting start took as its answer, from the pipeline's first delay. A failed turn backs off on the Config pipeline,
    // as every later turn does, rather than waiting for a tick.
    private async Task RefreshLoopAsync(bool askFirst, Exception? refused, CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(_options.RefreshInterval, _time);
        if (askFirst)
            await ZabbixAgentLoop.PassAsync(_name, "refresh", Status, _logger, token => RefreshAsync(refused, token), stopping).ConfigureAwait(false);
        while (await timer.WaitForNextTickAsync(stopping).ConfigureAwait(false))
            await ZabbixAgentLoop.PassAsync(_name, "refresh", Status, _logger, token => RefreshAsync(replay: null, token), stopping).ConfigureAwait(false);
    }

    // One refresh through the Config pipeline, which asks again after a failure or a refusal, with backoff, until the server
    // answers; `replay` is a refusal already answered, which the pipeline backs off from first. The held list stays meanwhile.
    private async Task RefreshAsync(Exception? replay, CancellationToken cancellationToken)
    {
        ZabbixActiveChecksResponse response;
        try
        {
            response = await ZabbixPipelineExecution.ExecuteAsync(_config, ActiveChecks, AskAsync, cancellationToken, replay).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            if (!IsRefreshFailure(failure, cancellationToken)) throw;
            return;                                                                       // the retries stopped: each attempt was logged
        }
        Apply(response);
    }

    // One attempt: the exchange and its reply. A failure and a refusal are logged here, once each, and thrown, so the pipeline
    // backs off from them; a refusal is the server's answer, a ZabbixServerRefusedException.
    private async ValueTask<ZabbixActiveChecksResponse> AskAsync(CancellationToken cancellationToken)
    {
        string? metadata = _options.HostMetadata ?? (_options.GetHostMetadataItemKey() is { } item ? await HostMetadataAsync(item, cancellationToken).ConfigureAwait(false) : null);
        // Where the host's passive agent listens, as Zabbix's agent sends it: ListenIP's first address, and a ListenPort other than 10050.
        var request = new ZabbixActiveChecksRequest(ActiveChecks, _options.HostName, metadata, ZabbixWire.AgentVersion, ZabbixWire.AgentVariant, Volatile.Read(ref _configRevision), Session)
        {
            IP = _options.ListenAddress,
            Port = _options.ListenPort is { } port && port != ZabbixWireClient.DefaultAgentPort ? port : null,
        };
        ZabbixOperation exchange = _telemetry.StartExchange(_name, request.Request);
        ZabbixActiveChecksResponse? response;
        try
        {
            ReadOnlyMemory<byte> reply = await _exchange!(JsonSerializer.SerializeToUtf8Bytes(request, ZabbixActiveAgentJson.Default.ZabbixActiveChecksRequest), cancellationToken).ConfigureAwait(false);
            response = JsonSerializer.Deserialize(reply.Span, ZabbixActiveAgentJson.Default.ZabbixActiveChecksResponse);
            // Both active_checks.c and agent 2 require a list until we hold a revision. Only then can a
            // successful reply omit data to mean "unchanged". Validate before updating health or taking commands.
            if (response is { Response: "success" })
            {
                if (response.ConfigurationRevision < 0)
                    throw new JsonException("The active checks reply has a negative configuration revision.");
                if (request.ConfigurationRevision == 0 && response.Data is null)
                    throw new JsonException("The active checks reply has no item list for revision zero.");
            }
        }
        catch (Exception failure)
        {
            _telemetry.Finish(exchange, failure);
            if (ZabbixAgentLoop.IsExchangeFailure(failure, cancellationToken)) AgentLog.ActiveChecksFailed(_logger, _name, failure);
            throw;
        }
        if (response is null || !string.Equals(response.Response, "success", StringComparison.Ordinal))
        {
            _telemetry.Finish(exchange, errorType: "refused");
            string reason = response?.Info ?? "no reply";
            AgentLog.ActiveChecksRefused(_logger, _name, reason);
            Status.Refused(reason);
            throw ZabbixServerRefusedException.ForRequest(ActiveChecks, reason);
        }
        _telemetry.Finish(exchange);
        return response;
    }

    // The HostMetadataItem's value, asked before each request as Zabbix's agents ask it (active_checks.c's process_config_item,
    // agent 2's processConfigItem): a check the agent makes of itself, which the key rules don't screen, on the agent's check
    // timeout, and cut to HOST_METADATA_LEN characters. An item that gives no value fails the request, as agent 2's
    // refreshActiveChecks does, rather than register the host by other metadata than its own; the failure isn't the
    // exchange's, so the refresh loop shows it as its fault, naming the item, and the next refresh asks again.
    private async ValueTask<string> HostMetadataAsync(ZabbixItemKey item, CancellationToken cancellationToken)
    {
        ZabbixAgentAnswer answer = await _handlers.AnswerOwnAsync(item, _options.CheckTimeout, _time, _logger, cancellationToken).ConfigureAwait(false);
        if (answer is not { IsSupported: true, Value: { } value })
            throw new InvalidOperationException($"The agent's HostMetadataItem, {item.Name}, gave no value, so the agent doesn't ask the server for its checks: {answer.Error ?? "the item gave none."}");
        return Characters(value, HostMetadataLength);
    }

    // HOST_METADATA_LEN, in characters as upstream counts them (UTF-8 code points, so a surrogate pair is one).
    private const int HostMetadataLength = 65_535;

    // The first `count` characters of `text`, a surrogate pair counted as one and never split.
    private static string Characters(string text, int count)
    {
        if (text.Length <= count) return text;
        int end = 0;
        for (int taken = 0; taken < count && end < text.Length; taken++)
            end += char.IsSurrogatePair(text, end) ? 2 : 1;
        return text[..end];
    }

    // A failure an ask logged: the exchange's, or the server's refusal. Anything else is a defect, PassAsync's to log.
    private static bool IsRefreshFailure(Exception failure, CancellationToken cancellationToken)
        => failure is ZabbixServerRefusedException || ZabbixAgentLoop.IsExchangeFailure(failure, cancellationToken);

    // A list the server handed over: its word on uploads, and its items when the revision moved, which patch the schedule.
    private void Apply(ZabbixActiveChecksResponse response)
    {
        Status.Configured(_time.GetUtcNow());
        Upload(response.Upload);
        // A server whose revision went back is another database's, whose command ids start over (active_checks.c does the same).
        if (response.Data is not null && (response.ConfigurationRevision ?? 0) < Volatile.Read(ref _configRevision))
        {
            lock (_commandsGate) _commandsTaken.Clear();
        }
        Take(response.Commands);
        if (response.Data is null) return;                                                // the revision matched: nothing changed
        FrozenDictionary<ulong, ZabbixItemAssignment> assignments = Assign(response.Data);
        Volatile.Write(ref _configRevision, response.ConfigurationRevision ?? 0);
        // Before the items that name them: a new item's check may run at once. A list without any has none.
        Volatile.Write(ref _regularExpressions, ZabbixGlobalRegularExpression.FromRows(response.RegularExpressions ?? []));
        Volatile.Write(ref _assignments, assignments);
        AgentLog.ActiveChecksReceived(_logger, _name, assignments.Count, response.ConfigurationRevision ?? 0);
        Schedule(assignments);
    }

    /// <summary>
    /// The item list by id, the last row of a repeated id winning. Upstream's <c>add_check</c> merges a repeated item into
    /// the one it holds and never refuses the list, so neither does this; the repeat is warned about once per list.
    /// </summary>
    private FrozenDictionary<ulong, ZabbixItemAssignment> Assign(IEnumerable<ZabbixItemAssignment> data)
    {
        var byId = new Dictionary<ulong, ZabbixItemAssignment>();
        int rows = 0;
        ulong repeated = 0UL;
        foreach (ZabbixItemAssignment assignment in data)
        {
            rows++;
            if (byId.ContainsKey(assignment.ItemId.Value) && repeated == 0) repeated = assignment.ItemId.Value;
            byId[assignment.ItemId.Value] = assignment;
        }
        if (repeated != 0) AgentLog.ActiveChecksRepeatItem(_logger, _name, repeated, rows - byId.Count);
        return byId.ToFrozenDictionary();
    }

    /// <summary>The server's word on history upload, from either reply.</summary>
    private void Upload(string? upload)
    {
        int paused = string.Equals(upload, Disabled, StringComparison.Ordinal) ? 1 : 0;
        if (Interlocked.Exchange(ref _uploadPaused, paused) != paused)
            AgentLog.UploadStateChanged(_logger, _name, paused == 1 ? "paused" : "resumed");
    }

    // ----- the checks ------------------------------------------------------------------------------------------

    /// <summary>An assigned item ready to collect.</summary>
    private sealed record Check(ulong ItemId, ZabbixItemKey Key, ZabbixItemDelay Delay, TimeSpan Timeout);

    /// <summary>
    /// One item the schedule holds, for as long as the lists assign it with the same key, delay and timeout: its check (none
    /// when its key or delay cannot be read, and then it is never due), when it is next due, and whether its check runs. A
    /// list that changes the item holds a new entry instead. Its state is the schedule's, read and written under its gate.
    /// </summary>
    private sealed class Scheduled(ZabbixItemAssignment assignment, Check? check)
    {
        /// <summary>The row of the list it was scheduled from.</summary>
        public ZabbixItemAssignment Assignment { get; } = assignment;

        /// <summary>The check; <see langword="null"/> when the item cannot be collected.</summary>
        public Check? Check { get; } = check;

        /// <summary>When it is next due, while it waits; <see langword="null"/> while it runs, or when it is never due again.</summary>
        public DateTimeOffset? At { get; set; }

        /// <summary>Whether the due queue holds it.</summary>
        public bool Queued { get; set; }

        /// <summary>Whether its check runs.</summary>
        public bool Running { get; set; }

        /// <summary>When its running check started on the wall clock, moved with a step back: its next due instant counts from it.</summary>
        public DateTimeOffset Since { get; set; }

        /// <summary>Whether <paramref name="row"/> assigns the item as this entry has it: the same key, delay and timeout.</summary>
        public bool IsAssignedBy(ZabbixItemAssignment row) => Assignment.Key == row.Key && Assignment.Delay == row.Delay && Assignment.Timeout == row.Timeout;
    }

    /// <summary>
    /// Patches the schedule with a new item list, as upstream's <c>add_check</c> does: an item the list repeats with the same
    /// key, delay and timeout keeps its next due instant and its check in flight; a new or changed one is due at once, or at
    /// the first instant of a scheduling delay, and is not supported when its key or delay cannot be read; one the list
    /// leaves out is dropped. A check still running for an item the list changed or dropped is not reported, and the item's
    /// new form waits for it, so an item never runs twice at once.
    /// </summary>
    private void Schedule(FrozenDictionary<ulong, ZabbixItemAssignment> assignments)
    {
        lock (_scheduling)
        {
            DateTimeOffset now = ReadClock();
            TimeZoneInfo zone = _time.LocalTimeZone;
            var scheduled = new Dictionary<ulong, Scheduled>(assignments.Count);
            foreach (ZabbixItemAssignment assignment in assignments.Values)
            {
                scheduled[assignment.ItemId.Value] = _scheduled.TryGetValue(assignment.ItemId.Value, out Scheduled? held) && held.IsAssignedBy(assignment)
                    ? held
                    : Prepare(assignment, now, zone);
            }
            _scheduled = scheduled;
            Requeue();
            _changed.TrySetResult();
        }
    }

    // A new or changed item: its check, due at once (or at the first instant of a scheduling delay, which waits for it); an
    // item whose key or delay cannot be read is not supported, said once, and never due.
    private Scheduled Prepare(ZabbixItemAssignment assignment, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!ZabbixItemKey.TryParse(assignment.Key.ToString(), out ZabbixItemKey key))
        {
            Admit(assignment.ItemId.Value, "The item key cannot be parsed.", supported: false, now);
            return new Scheduled(assignment, check: null);
        }
        if (!ZabbixItemDelay.TryParse(assignment.Delay.ToString(), out ZabbixItemDelay? delay, out string? error))
        {
            AgentLog.ItemDelayInvalid(_logger, _name, assignment.ItemId.Value, assignment.Key.ToString(), error);
            Admit(assignment.ItemId.Value, error, supported: false, now);
            return new Scheduled(assignment, check: null);
        }
        TimeSpan timeout = assignment.Timeout?.Length is { } length && length > TimeSpan.Zero ? length : _options.CheckTimeout;
        return new Scheduled(assignment, new Check(assignment.ItemId.Value, key, delay, timeout))
        {
            At = delay.IsScheduling ? delay.GetNextCheck(now, zone, unchecked((long)assignment.ItemId.Value)) : now,
        };
    }

    // The due queue anew, from the items that wait: after a list, and after a step back moved their instants.
    private void Requeue()
    {
        foreach ((Scheduled queued, _) in _queue.UnorderedItems) queued.Queued = false;
        _queue.Clear();
        foreach (Scheduled item in _scheduled.Values)
        {
            if (!item.Running) Enqueue(item);
        }
    }

    private void Enqueue(Scheduled item)
    {
        if (item.At is not { } at) return;
        _queue.Enqueue(item, at);
        item.Queued = true;
    }

    /// <summary>
    /// One paired reading of the wall and monotonic clocks, under the schedule's gate so the readings are in order: a step
    /// back since the last one moves the schedule with it (<see cref="Shift"/>).
    /// </summary>
    private DateTimeOffset ReadClock()
    {
        DateTimeOffset now = _time.GetUtcNow();
        long nowAt = _time.GetTimestamp();
        if (_clockRead && Step(_lastWall, _lastAt, now, nowAt) is { } back) Shift(back);
        (_lastWall, _lastAt, _clockRead) = (now, nowAt, true);
        return now;
    }

    // The check loop: each due check runs as soon as one of MaxConcurrentChecks workers is free, on its own, and its item is
    // queued again from its own delay when it ends, so a slow check holds up only itself; upstream's agent 2 runs each item
    // on its own too. Stopping cancels the checks that run and waits for them.
    private Task CheckLoopAsync(CancellationToken stopping)
        => Parallel.ForEachAsync(DueAsync(stopping), new ParallelOptions { MaxDegreeOfParallelism = _options.MaxConcurrentChecks, CancellationToken = stopping }, CollectAsync);

    /// <summary>
    /// The checks as they fall due, earliest first, each marked running as it is handed out. A worker asks for the next only
    /// when it is free, so a due check waits for a free worker, never for another check's round.
    /// </summary>
    private async IAsyncEnumerable<(Scheduled Item, DateTimeOffset Clock)> DueAsync([EnumeratorCancellation] CancellationToken stopping)
    {
        while (true)
        {
            Task changed;
            TimeSpan? wait = null;
            Scheduled? due = null;
            DateTimeOffset now;
            lock (_scheduling)
            {
                now = ReadClock();
                if (_changed.Task.IsCompleted) _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                changed = _changed.Task;
                while (_queue.TryPeek(out Scheduled? next, out DateTimeOffset at))
                {
                    if (at > now)
                    {
                        wait = at - now;
                        break;
                    }
                    _queue.Dequeue();
                    next.Queued = false;
                    ulong itemId = next.Assignment.ItemId.Value;
                    if (_running.ContainsKey(itemId)) continue;                                // the item's earlier form still runs: queued again when it ends
                    next.Running = true;
                    next.At = null;
                    next.Since = now;
                    _running[itemId] = next;
                    due = next;
                    break;
                }
            }
            if (due is not null)
            {
                yield return (due, now);
                continue;
            }
            await WaitAsync(wait, changed, stopping).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until the next check is due, <paramref name="wait"/> from now (a day at a time at most: a scheduling interval
    /// can put it months away, md31 in February, and a timer takes at most about 49.7 days), or until the schedule changes
    /// (a list applied, a check ended); with nothing queued, until it changes.
    /// </summary>
    private async Task WaitAsync(TimeSpan? wait, Task changed, CancellationToken stopping)
    {
        if (wait is not { } span)
        {
            await changed.WaitAsync(stopping).ConfigureAwait(false);
            return;
        }
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        Task due = Task.Delay(span > s_longestWait ? s_longestWait : span, _time, waiting.Token);
        await Task.WhenAny(due, changed).ConfigureAwait(false);
        await waiting.CancelAsync().ConfigureAwait(false);                                     // the schedule changed first: its timer goes
        stopping.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// How far the wall clock was stepped back between two paired readings (wall and monotonic): the wall's move less the
    /// monotonic time that passed, when that is more than a second back (upstream's own resolution: its loop looks every
    /// second); <see langword="null"/> otherwise, so reading jitter and a slewed clock are not steps.
    /// </summary>
    private TimeSpan? Step(DateTimeOffset from, long fromAt, DateTimeOffset to, long toAt)
        => (to - from) - _time.GetElapsedTime(fromAt, toAt) is var step && step < -TimeSpan.FromSeconds(1) ? step : null;

    /// <summary>
    /// The wall clock was stepped back by <paramref name="delta"/> (negative, from <see cref="Step"/>): every due instant,
    /// and the start a running check's next due counts from, moves with it, so collection goes on at its cadence instead of
    /// pausing for the size of the step. Upstream active_checks.c does the same ("the system time has been pushed back,
    /// adjusting active check schedule", <c>update_schedule</c>). The due instants stay on the wall clock because a
    /// scheduling delay (<c>md1-5h9</c>) names wall-clock instants; a forward step needs nothing, since the overdue checks
    /// are collected once and rescheduled from the new time.
    /// </summary>
    private void Shift(TimeSpan delta)
    {
        AgentLog.ClockSteppedBack(_logger, _name, -delta);
        foreach (Scheduled item in _scheduled.Values)
        {
            if (item.At is { } at) item.At = at + delta;
            if (item.Running) item.Since += delta;
        }
        Requeue();
    }

    private async ValueTask CollectAsync((Scheduled Item, DateTimeOffset Clock) due, CancellationToken cancellationToken)
    {
        (Scheduled item, DateTimeOffset clock) = due;
        ZabbixAgentAnswer? answer = null;
        try
        {
            if (item.Check is { } check)
            {
                await ZabbixAgentLoop.PassAsync(_name, "checks", Status, _logger, async token =>
                {
                    answer = await _handlers.AnswerLoggedAsync(check.Key, check.Timeout, _time, _logger, token).ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            Finish(item, answer, clock);
        }
    }

    /// <summary>
    /// A check ended: its answer is reported when the schedule still holds the item as the check found it, and the item is
    /// queued again from its own delay, counted from when the check started, or from now when the check overran it. An
    /// item a list changed or dropped meanwhile is not reported; its new form, which waited for this check, is queued.
    /// </summary>
    private void Finish(Scheduled item, ZabbixAgentAnswer? answer, DateTimeOffset clock)
    {
        ulong itemId = item.Assignment.ItemId.Value;
        lock (_scheduling)
        {
            DateTimeOffset after = ReadClock();                                                 // a step back meanwhile moved item.Since too
            item.Running = false;
            _running.Remove(itemId);
            if (_scheduled.TryGetValue(itemId, out Scheduled? held) && ReferenceEquals(held, item) && item.Check is { } check)
            {
                if (answer is not null) Report(check, answer, clock);
                TimeZoneInfo zone = _time.LocalTimeZone;
                long seed = unchecked((long)itemId);
                DateTimeOffset? again = check.Delay.GetNextCheck(item.Since, zone, seed);
                if (again <= after) again = check.Delay.GetNextCheck(after, zone, seed);         // the check overran its next one
                item.At = again;                                                                 // none: never due again (upstream's ZBX_JAN_2038)
                Enqueue(item);
            }
            else if (held is { Running: false, Queued: false })
            {
                Enqueue(held);
            }
            _changed.TrySetResult();
        }
    }

    // What a check answered, as the server reads it: a value, or not supported with the reason. A supported key with no
    // value this time sends nothing: the item keeps its last value and its state.
    private void Report(Check check, ZabbixAgentAnswer answer, DateTimeOffset clock)
    {
        if (!answer.IsSupported)
        {
            AgentLog.CheckNotSupported(_logger, _name, check.Key, answer.Error ?? "not supported");
            Admit(check.ItemId, answer.Error ?? "not supported", supported: false, clock);
        }
        else if (answer.Value is { } value)
        {
            Admit(check.ItemId, value, supported: true, clock);
        }
    }

    /// <summary>
    /// A value enters the buffer, and its state travels with it. A refusal by the store's policy is the store's to count; a
    /// store already completed (the agent stopping) is said here. Its id waits for the send loop (<see cref="Number"/>).
    /// </summary>
    private void Admit(ulong itemId, string value, bool supported, ZabbixClock clock)
    {
        if (_store is not { } store) return;
        bool written = store.TryWrite(new ZabbixAgentDataItem(itemId, value, clock.Seconds, clock.Nanoseconds, supported ? null : 1));
        if (!written && store.IsCompleted) AgentLog.CollectedAfterClose(_logger, _name, itemId);
    }

    // ----- the remote commands -----------------------------------------------------------------------------------

    // Queues the commands not taken yet. The refresh loop is the one caller, after the start that waited for the server.
    private void Take(IReadOnlyList<ZabbixAgentCommand>? commands)
    {
        if (commands is not { Count: > 0 }) return;
        long now = _time.GetTimestamp();
        lock (_commandsGate)
        {
            ExpireCommands(now);
            int deferred = 0;
            foreach (ZabbixAgentCommand command in commands)
            {
                if (command is not { Id: { } id, Command.Length: > 0 } || _commandsTaken.ContainsKey(id)) continue;
                if (_commandsTaken.Count < CommandHistoryCapacity && Prepare(command, id) is var queued
                    && queued.Bytes <= CommandQueueBytes - _commandBytes && _commands.Writer.TryWrite(queued))
                {
                    _commandsTaken.Add(id, now);
                    _commandBytes += queued.Bytes;
                }
                else
                {
                    deferred++;
                }
            }
            if (deferred > 0) AgentLog.CommandsDeferred(_logger, _name, deferred);
        }
    }

    // Authorization is decided before the queue retains the command text. A denied, malformed or individually oversized
    // command keeps only its id and fixed error; its result still goes back through the bounded command workers.
    private QueuedCommand Prepare(ZabbixAgentCommand command, ulong id)
    {
        string text = command.Command!;
        bool wait = command.Wait is not 0;
        TimeSpan timeout = command.Timeout?.Length is { } length && length > TimeSpan.Zero ? length : _options.CheckTimeout;
        long bytes = (long)text.Length * sizeof(char);
        if (bytes > CommandQueueBytes) return new(id, null, wait, timeout, OversizedCommand, 0, Received: true);
        if (!ZabbixItemKey.TryCreate("system.run", [text, wait ? "wait" : "nowait"], out ZabbixItemKey key))
            return new(id, null, wait, timeout, InvalidCommand, 0, Received: false);
        if (!_handlers.KeyRules.Allows(key)) return new(id, null, wait, timeout, DeniedCommand, 0, Received: true);
        return new(id, text, wait, timeout, null, bytes, Received: true);
    }

    // The independent sweep makes the capped id history time-driven even when no later active-check reply arrives.
    private async Task ExpireCommandsAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(s_commandSweep, _time);
        while (await timer.WaitForNextTickAsync(stopping).ConfigureAwait(false))
        {
            lock (_commandsGate) ExpireCommands(_time.GetTimestamp());
        }
    }

    private void ExpireCommands(long now)
    {
        foreach (ulong old in _commandsTaken.Where(taken => _time.GetElapsedTime(taken.Value, now) >= s_commandLife).Select(taken => taken.Key).ToList()) _commandsTaken.Remove(old);
    }

    // Visible to the focused tests without exposing command text.
    internal (int Remembered, long Bytes) CommandRetention
    {
        get { lock (_commandsGate) return (_commandsTaken.Count, _commandBytes); }
    }

    // Apart from the checks, so a long command holds up neither them nor the next item list.
    private Task CommandLoopAsync(CancellationToken stopping)
        => Parallel.ForEachAsync(_commands.Reader.ReadAllAsync(stopping), new ParallelOptions { MaxDegreeOfParallelism = _options.MaxConcurrentChecks, CancellationToken = stopping }, RunAsync);

    /// <summary>
    /// Runs one remote command as upstream's agent does (<c>process_command</c>): as the check
    /// <c>system.run[command,wait]</c> or <c>[command,nowait]</c>, which the agent's key rules must allow and a handler of its
    /// items answer. The result goes at once, in an <c>agent data</c> of its own.
    /// </summary>
    private async ValueTask RunAsync(QueuedCommand command, CancellationToken cancellationToken)
    {
        try
        {
            ZabbixAgentCommandResult result = new(command.Id, null, command.Error ?? InvalidCommand);
            if (command.Received) AgentLog.CommandReceived(_logger, _name, command.Id);
            if (command.Command is { } text
                && ZabbixItemKey.TryCreate("system.run", [text, command.Wait ? "wait" : "nowait"], out ZabbixItemKey key))
            {
                ZabbixAgentAnswer answer = await _handlers.AnswerLoggedAsync(key, command.Timeout, _time, _logger, cancellationToken).ConfigureAwait(false);
                result = answer.IsSupported ? new(command.Id, answer.Value ?? string.Empty, null) : new(command.Id, null, answer.Error ?? "not supported");
            }
            using var expiry = new CancellationTokenSource(s_commandLife, _time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, expiry.Token);
            try
            {
                await ZabbixPipelineExecution.ExecuteAsync(_config, AgentData, token => ReportAsync(result, token), linked.Token).ConfigureAwait(false);
            }
            catch (Exception failure) when (ZabbixAgentLoop.IsExchangeFailure(failure, cancellationToken))
            {
                AgentLog.CommandResultLost(_logger, _name, command.Id, failure);
            }
        }
        finally
        {
            lock (_commandsGate) _commandBytes -= command.Bytes;
        }
    }

    // One attempt. The server reads the results before it answers, whatever it answers about the values (recv_agenthistory),
    // so any reply is the end of it.
    private async ValueTask<bool> ReportAsync(ZabbixAgentCommandResult result, CancellationToken cancellationToken)
    {
        var request = new ZabbixAgentDataRequest(AgentData, null, Session, _options.HostName, ZabbixWire.AgentVersion, ZabbixWire.AgentVariant, [result]);
        ZabbixOperation exchange = _telemetry.StartExchange(_name, request.Request);
        try
        {
            ReadOnlyMemory<byte> reply = await _exchange!(JsonSerializer.SerializeToUtf8Bytes(request, ZabbixActiveAgentJson.Default.ZabbixAgentDataRequest), cancellationToken).ConfigureAwait(false);
            _ = JsonSerializer.Deserialize(reply.Span, ZabbixActiveAgentJson.Default.ZabbixAgentResponse);
        }
        catch (Exception failure)
        {
            _telemetry.Finish(exchange, failure);
            throw;
        }
        _telemetry.Finish(exchange);
        return true;
    }

    // ----- the uploads -----------------------------------------------------------------------------------------

    /// <summary>
    /// Gives each value of a batch its id the first time it's sent. The ids ascend in the order the store hands values out,
    /// which is the order they're sent in: the server drops a value whose id isn't above the session's last (id &lt;= last_id).
    /// So values an earlier process left in a durable store go before this one's own, whatever ids they had there. The batch
    /// is the same one until it has its answer, so a retry sends it with the ids it has.
    /// </summary>
    private void Number(IReadOnlyList<ZabbixAgentDataItem> batch)
    {
        foreach (ZabbixAgentDataItem item in batch)
        {
            if (item.Id == 0) item.Id = ++_lastId;
        }
    }

    private async ValueTask<ZabbixDelivery> DeliverAsync(IReadOnlyList<ZabbixAgentDataItem> batch, CancellationToken cancellationToken)
    {
        if (IsUploadPaused) return new(ZabbixSendOutcome.Held);                                  // the server's word: hold, do not send
        Number(batch);
        var request = new ZabbixAgentDataRequest(AgentData, batch, Session, _options.HostName, ZabbixWire.AgentVersion, ZabbixWire.AgentVariant);
        ZabbixOperation exchange = _telemetry.StartExchange(_name, request.Request);
        ZabbixAgentResponse? response;
        try
        {
            ReadOnlyMemory<byte> reply = await _exchange!(JsonSerializer.SerializeToUtf8Bytes(request, ZabbixActiveAgentJson.Default.ZabbixAgentDataRequest), cancellationToken).ConfigureAwait(false);
            response = JsonSerializer.Deserialize(reply.Span, ZabbixActiveAgentJson.Default.ZabbixAgentResponse);
        }
        catch (Exception failure)
        {
            _telemetry.Finish(exchange, failure);
            if (!ZabbixAgentLoop.IsExchangeFailure(failure, cancellationToken)) throw;   // the send loop logs it as a fault and keeps the batch
            return new(ZabbixSendOutcome.Retried);
        }
        Upload(response?.Upload);
        if (response is not null && string.Equals(response.Response, "success", StringComparison.Ordinal))
        {
            _telemetry.Finish(exchange);
            // the server counts inside its answer the values it did not take (an item that isn't this host's any more)
            return new(ZabbixSendOutcome.Delivered, ZabbixDelivery.FailedIn(response.Info));
        }
        if (IsUploadPaused)
        {
            _telemetry.Finish(exchange, errorType: "upload_disabled");
            return new(ZabbixSendOutcome.Held);
        }
        _telemetry.Finish(exchange, errorType: "refused");
        AgentLog.AgentDataRefused(_logger, _name, response?.Info ?? "no reply");
        return new(ZabbixSendOutcome.Retried);                                                // upstream keeps the buffer and sends it again
    }

    private async Task HeartbeatLoopAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(_options.HeartbeatInterval, _time);
        var request = new ZabbixHeartbeatRequest("active check heartbeat", _options.HostName, (int)_options.HeartbeatInterval.TotalSeconds, ZabbixWire.AgentVersion, ZabbixWire.AgentVariant);
        byte[] frame = JsonSerializer.SerializeToUtf8Bytes(request, ZabbixActiveAgentJson.Default.ZabbixHeartbeatRequest);
        while (await timer.WaitForNextTickAsync(stopping).ConfigureAwait(false))
        {
            try { await _notify!(frame, stopping).ConfigureAwait(false); }
            catch (Exception failure) when (ZabbixFrames.IsExchangeFailure(failure))
            {
                AgentLog.HeartbeatFailed(_logger, _name, failure);
            }
        }
    }
}
