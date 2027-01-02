// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Globalization;
using Community.Zabbix.Hosting;
using Community.Zabbix.Listening;
using Community.Zabbix.Protocol;
using Community.Zabbix.Proxy;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.Logging;
using Polly;

namespace Community.Zabbix;

/// <summary>
/// Hosts an active proxy: a trapper into a store, the store uploaded as <c>proxy data</c>, and the configuration
/// pulled on a cadence and merged.
/// </summary>
/// <remarks>
/// <see cref="CreateBuilder"/> builds one, and <c>AddZabbixActiveProxy</c> registers one in an application's host, with the
/// same verbs (<see cref="ZabbixActiveProxyBuilderExtensions"/>, <see cref="ZabbixProxyBuilderExtensions"/>, the store's and
/// the listener's). A proxy constructed directly reads its <see cref="Options"/> when it starts.
/// <para>A trapped value is admitted by Zabbix's own rules (<see cref="ZabbixProxyAdmission"/>) or refused with "failed". As
/// upstream's <c>datasender.c</c>, every <see cref="ZabbixProxyOptions.DataInterval"/> (and at once while there is
/// <c>more</c>) a page is leased from the store and sent with the store's sequences as ids, an empty one when nothing is
/// waiting, since the server hands its tasks (remote commands) to a proxy in its reply; only <c>success</c>
/// acknowledges it, so the server's <c>last_id</c> de-duplicates a re-send. Caller rows the server can never read are
/// dropped, logged and counted; <c>upload: disabled</c> holds the page (back-pressure). The passive
/// proxy runs the same turn.</para>
/// <para>The loop is its own rather than <c>ZabbixSendLoop</c>, which loses the batch in flight on a crash and has no
/// "hold". A turn that fails is sent again through the proxy's <see cref="ZabbixResilienceOptions.Upload"/> pipeline, from 0.5
/// to 5 seconds with jitter, with the same pages and ids. A configuration that can't be pulled, or that the server refuses,
/// is asked for again through its <see cref="ZabbixResilienceOptions.Config"/> pipeline, from 2 to 60 seconds with jitter,
/// rather than at the next tick; once connected, a pull may take upstream's 600 seconds, so a large configuration isn't cut
/// at the connection's <see cref="ZabbixConnectionOptions.Timeout"/>.</para>
/// <para>The start makes no call (docs/adr/0020-start-without-the-server.md): the first <c>proxy config</c> is the
/// configuration loop's first turn, on the same pipeline as every later one, so a server that is down or slow doesn't hold
/// up the host's start. The trapper opens with the start; until the first configuration is admitted the admission is
/// <see cref="ZabbixProxyAdmission.Empty"/>, so a frame of values is answered "failed" whole, which has an agent
/// keep its values and send them again, and <c>active checks</c> fails for every host. <see cref="ZabbixProxyOptions.WaitForServerAtStart"/> has the
/// start await the server's first answer instead: a configuration, or a refusal, after which the loop asks again. Until the first configuration the status says the proxy is waiting
/// for one, which its health check reports.</para>
/// <para>
/// Any thread may start, stop or read the proxy; set its <see cref="Options"/> before it starts.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
///     .WithServer("zbx-server-01")
///     .ListenAnyIP(10051)
///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
///     .Build();
/// await proxy.StartAsync();
/// </code>
/// </example>
public class ZabbixActiveProxy : ZabbixComponent
{
    private bool _released;
    private readonly Func<ZabbixStorePolicy<ZabbixValue>, ILoggerFactory, TimeProvider, IMeterFactory?, ZabbixStore<ZabbixValue>>? _history;
    private readonly IConnectionListenerFactory? _transport;
    private readonly ILogger _logger;
    private readonly IMeterFactory? _meters;
    private readonly ZabbixWireTelemetry? _wire;
    private readonly ZabbixProxyTelemetry _telemetry;
    private readonly ZabbixProxyAgents _agents;                         // what is held of the agents that report here
    private readonly CancellationTokenSource _stoppingConfig = new();
    private readonly CancellationTokenSource _stoppingUpload = new();
    private readonly ZabbixPipelines? _containerPipelines;
    private ZabbixPipelines? _pipelines;                                                   // the proxy's own, when no container gave them
    private ZabbixProxyAdmission _admission = ZabbixProxyAdmission.Empty;
    private Running? _running;                                                             // what StartingAsync built; null before it
    private ZabbixProxyStores? _stores;                                                    // the stores until they are disposed
    private ZabbixProxyTaskRunner? _taskRunner;                                            // runs the server's tasks apart from the uploads

    /// <summary>Completes when every task the server handed back so far has run and its result is stored; for tests.</summary>
    internal Task TasksIdleAsync() => _taskRunner?.IdleAsync() ?? Task.CompletedTask;

    private ZabbixListener? _trapper;                                                      // owned: disposed with the host
    private ZabbixNodeLink? _link;                                                         // the uplink's connection, owned
    // A session per process, as the upstream proxy's token: 32 hex digits, the only length the server accepts.
    private readonly string _session = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
    private Task _pullingConfig = Task.CompletedTask;
    private Task _uploading = Task.CompletedTask;
    private volatile bool _uploadFailing;                       // the last page sent wasn't taken
    private volatile bool _drainEndsAtFailure;                  // stopping, over a durable store: OnStopAsync
    private bool _started;

    /// <summary>A proxy to set up through <see cref="Options"/>; <see cref="ZabbixProxyOptions.Name"/> is required by the start.</summary>
    public ZabbixActiveProxy()
        : this(new ZabbixProxyOptions())
    {
    }

    /// <summary>A proxy as <paramref name="options"/> says.</summary>
    /// <param name="options">The proxy's options, read when it starts; <see cref="ZabbixProxyOptions.Name"/> is required by the start.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ZabbixActiveProxy(ZabbixProxyOptions options)
        : this(options, null, null, null)
    {
    }

    /// <summary>A proxy as <paramref name="options"/> says, with the application's logging, clock and meters.</summary>
    /// <param name="options">The proxy's options, read when it starts; <see cref="ZabbixProxyOptions.Name"/> is required by the start.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock; the system's when <see langword="null"/>.</param>
    /// <param name="meters">The meter factory to count with; the proxy owns its meter when <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ZabbixActiveProxy(ZabbixProxyOptions options, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(null, options, null, null, loggers, time, meters)
    {
    }

    /// <summary>A registration's proxy: its name and the container's transport and store.</summary>
    /// <param name="name">The proxy's name as the server knows it.</param>
    /// <param name="options">The proxy's options.</param>
    /// <param name="history">Builds the history store; the in-memory store when <see langword="null"/>.</param>
    /// <param name="transport">The connection layer.</param>
    /// <param name="loggers">Where to log.</param>
    /// <param name="time">The clock.</param>
    /// <param name="meters">Where to count.</param>
    /// <param name="wire">The framed wire's telemetry from the container, which the uplink's exchanges report to; the process-wide one when <see langword="null"/>.</param>
    /// <param name="pipelines">The container's pipelines for the proxy; its own, from its options, when <see langword="null"/>.</param>
    internal ZabbixActiveProxy(string? name, ZabbixProxyOptions options, Func<ZabbixStorePolicy<ZabbixValue>, ILoggerFactory, TimeProvider, IMeterFactory?, ZabbixStore<ZabbixValue>>? history, IConnectionListenerFactory? transport,
        ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters = null, ZabbixWireTelemetry? wire = null, ZabbixPipelines? pipelines = null)
        : base(name, loggers, time)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        _history = history;
        _transport = transport;
        _logger = Loggers.CreateLogger<ZabbixActiveProxy>();
        _meters = meters;
        _wire = wire;
        _containerPipelines = pipelines;
        _telemetry = new ZabbixProxyTelemetry(meters, Time);
        _agents = new ZabbixProxyAgents(() => Options.HostName ?? Name, Time, new ZabbixProxyNameLookup(Time));
        Status = new ZabbixComponentStatus(Name);
    }

    /// <summary>
    /// Starts a builder for the proxy named <paramref name="name"/>: its server, who may reach its trapper, its store, and
    /// its logging.
    /// </summary>
    /// <param name="name">The proxy's name as the server knows it.</param>
    /// <returns>A builder whose <see cref="ZabbixActiveProxyBuilder.Build"/> returns the proxy.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
    ///     .WithServer("zbx-server-01")
    ///     .WithServer("zbx-server-02")
    ///     .ListenAnyIP(10051)
    ///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    ///     .UseEntityFrameworkStore(db =&gt; db.UseSqlite("Data Source=proxy.db"))
    ///     .Build();
    /// </code>
    /// </example>
    public static ZabbixActiveProxyBuilder CreateBuilder(string name) => new(name);

    /// <summary>What the proxy reads when it starts.</summary>
    public ZabbixProxyOptions Options { get; }

    /// <inheritdoc/>
    private protected override string DefaultName => Options.Name ?? string.Empty;

    /// <inheritdoc/>
    private protected override void CheckReady()
    {
        if (string.IsNullOrWhiteSpace(Name)) throw new InvalidOperationException("The proxy cannot start without a name: set Options.Name to its name as the server knows it.");
        ZabbixOptionsCheck.RequireValid(Name, Options, new ZabbixProxyOptionsValidator(), new ZabbixProxyServersValidator(), new ZabbixProxyProtocolValidator());
    }

    /// <summary>The configuration held now.</summary>
    public ZabbixProxyConfiguration Configuration => Volatile.Read(ref _admission).Configuration;

    /// <summary>The admission rule in force: the configuration's, for the protocol version announced.</summary>
    public ZabbixProxyAdmission Admission => Volatile.Read(ref _admission);

    /// <summary>The uplink's connection, which the host owns; <see langword="null"/> before start and after disposal.</summary>
    internal ZabbixNodeLink? Link => Volatile.Read(ref _link);

    /// <summary>The uplink; <see langword="null"/> before start.</summary>
    internal ZabbixProxyUplink? Uplink => _running?.Uplink;

    /// <summary>The session the server de-duplicates the proxy's history on: one per process, as Zabbix's proxy has one.</summary>
    public string Session => _session;

    /// <summary>The trapper's listener, once the proxy has started: its local endpoint and the connections in flight; <see langword="null"/> without a trapper (<see cref="ZabbixProxyOptions.UseTrapper"/>).</summary>
    public ZabbixListener? Listener => _running?.Trapper;

    /// <summary>
    /// Gets the end points the proxy's trapper accepts connections on, once the proxy has started: with port 0 in the
    /// trapper's <see cref="ZabbixListenerOptions.Port"/>, the port the system chose. Empty before the start, after the
    /// stop, and without a trapper.
    /// </summary>
    public IReadOnlyList<System.Net.EndPoint> LocalEndPoints => Listener?.LocalEndPoints ?? [];

    /// <summary>Where the proxy keeps its history until the server has it; <see langword="null"/> before start and after stop.</summary>
    public ZabbixStore<ZabbixValue>? Store => _stores?.History;

    /// <summary>
    /// Where a caller writes discovery check results to be uploaded as <c>discovery data</c>; <see langword="null"/> before
    /// start and after stop. Write a result with
    /// <see cref="ZabbixProxyDiscovery.WriteAsync(System.Threading.Channels.ChannelWriter{ZabbixProxyDiscoveryItem}, ZabbixProxyDiscoveredHost, CancellationToken)"/>:
    /// a raw <see cref="ZabbixProxyDiscoveryItem"/> is one row of a protocol (an address's service rows, then the
    /// <c>dcheck</c> 0 row that closes the host), and services written without their closing row wait on the server for ever.
    /// </summary>
    public ZabbixStore<ZabbixProxyDiscoveryItem>? DiscoveryStore => _stores?.Discovery;

    /// <summary>Where a caller writes unknown active-agent hosts to be uploaded as <c>auto registration</c>; <see langword="null"/> before start and after stop.</summary>
    public ZabbixStore<ZabbixProxyAutoregistrationItem>? AutoregistrationStore => _stores?.Autoregistration;

    /// <summary>Where a caller writes interface availability changes to be uploaded as <c>interface availability</c>; <see langword="null"/> before start and after stop.</summary>
    public ZabbixStore<ZabbixProxyAvailabilityItem>? AvailabilityStore => _stores?.Availability;

    /// <summary>Where a caller writes task results (for a task <see cref="ZabbixProxyResponse.Tasks"/> handed over) to be uploaded as <c>tasks</c>; <see langword="null"/> before start and after stop.</summary>
    public ZabbixStore<ZabbixProxyTaskResult>? TasksStore => _stores?.Tasks;

    /// <summary>Whether the server has disabled uploads and the proxy is holding its history.</summary>
    public bool IsHeld => _running?.Sender.IsHeld ?? false;

    /// <summary>What the proxy is doing: its store, its uploads and its faults, as an agent reports them.</summary>
    public ZabbixComponentStatus Status { get; private set; }

    private protected override Task OnStartingAsync(CancellationToken cancellationToken) => PrepareAsync(cancellationToken);

    private async Task<Running> PrepareAsync(CancellationToken cancellationToken)
    {
        if (_running is { } prepared) return prepared;
        ZabbixStorePolicy<ZabbixValue> policy = Options.StoragePolicy(value => Admission.Knows(value));    // a host the server never named is refused at the door
        ZabbixProxyStores stores = ZabbixProxyStores.Create(Name, Options, _history, policy, Loggers, _meters, Time);
        _stores = stores;
        await stores.History.OpenAtStartAsync(cancellationToken).ConfigureAwait(false);
        Status = new ZabbixComponentStatus(Name);
        Status.ExpectConfiguration();                                                     // degraded from the start until the first configuration
        Status.Attach(stores.History);
        // The one server or HA cluster: the start has checked that Server names one.
        IReadOnlyList<ZabbixServerNode> nodes = ZabbixServerActive.Parse(Options.Server!, CultureInfo.InvariantCulture)[0];
        // allowLarge: upstream's proxy receives its configuration with zbx_tcp_recv_large (commshigh.c 8.0:169), up to 16 GiB,
        // as the passive path reads it. The data exchange's replies are small; accepting the large flag on them too is
        // lenient, not wrong. Both exchanges are one link, so they share its nodes and the node that last answered.
        // The host owns the link (a certificate's key among it) and disposes it with itself.
        var link = new ZabbixNodeLink(nodes, Options.Connection, Time, Loggers.CreateLogger<ZabbixProxyUplink>(), _wire);
        Interlocked.Exchange(ref _link, link)?.Dispose();
        // The requests carry the name the server knows the proxy by; the logs and metrics keep the proxy's own.
        var uplink = new ZabbixProxyUplink(link.Exchange(followRedirects: false, allowLarge: true), Options.HostName ?? Name,
            Options.ProtocolVersion, Time, Loggers.CreateLogger<ZabbixProxyUplink>(), _session, _telemetry,
            configExchange: link.Exchange(followRedirects: false, allowLarge: true, ConfigExchangeTimeout), component: Name);
        // The container's pipelines, or, for a proxy constructed without one, the proxy's own, built from its options now.
        ZabbixPipelines pipelines = _containerPipelines ?? (_pipelines = ZabbixPipelines.Create(typeof(ZabbixActiveProxy), Name, Options.Resilience, Loggers, Time,
            new ZabbixPipelineRole(ZabbixConnectionRole.Config, ZabbixRetryGates.Config), new ZabbixPipelineRole(ZabbixConnectionRole.Upload, ZabbixProxyPaging.UploadGate)));
        ZabbixProxyStatisticsCallback? onStatistics = Options.StatisticsHandler;
        ZabbixProxyQueueCallback? onQueue = Options.QueueHandler;
        // No trapper (UseTrapper false): the proxy takes no values from agents or senders, only its providers' and stores'.
        _trapper = Options.UseTrapper
            ? new ZabbixListener(Options.Trapper, (request, cancellation) => HandleAsync(stores, onStatistics, onQueue, request, cancellation), _transport ?? ZabbixSocketTransport.Create(Loggers), Loggers, Time, _meters)
            {
                Owner = $"the trapper of the active proxy '{Name}'",
                ConfiguredPsks = new ZabbixProxyPskSource(() => Configuration),
            }
            : null;
        ZabbixListener? trapper = _trapper;
        // What the builder's AddProvider and OnTask gave, read with the rest of the options at start.
        IReadOnlyList<ZabbixProxyDataCallback> providers = [.. Options.Providers];
        ZabbixProxyTaskCallback? onTask = Options.TaskHandler;
        var taskRunner = new ZabbixProxyTaskRunner(Name, () => onTask, stores.Tasks, _logger, Time);
        _taskRunner = taskRunner;
        var sender = new ZabbixProxyDataSender(Name, stores, Options.PageSize, () => Configuration, () => providers, taskRunner, _telemetry, _logger, Time, Status, _agents);
        var running = new Running(stores, uplink, trapper, sender, providers, pipelines.Get(ZabbixConnectionRole.Config), pipelines.Get(ZabbixConnectionRole.Upload));
        _running = running;
        // No call to the server: the trapper binds on the empty admission, on which every frame of values is answered
        // "failed", so its sender keeps them, until the configuration loop's first turn admits a configuration.
        if (trapper is not null) await trapper.OnStartingAsync(cancellationToken).ConfigureAwait(false);
        return running;
    }

    private protected override async Task OnStartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, true)) return;
        Running running = await PrepareAsync(cancellationToken).ConfigureAwait(false);
        // The trapper opens with the start either way: until a configuration is admitted it answers "failed", and agents keep their values.
        if (running.Trapper is { } trapper) await trapper.OnStartAsync(cancellationToken).ConfigureAwait(false);
        bool waited = Options.WaitForServerAtStart;
        ZabbixProxyRefusedException? refused = null;
        if (waited)
        {
            // The caller asked to wait for the server: the start ends with its first answer. A configuration is admitted; a
            // refusal (a proxy it doesn't know, a version it doesn't serve) says the server was reached, so the start
            // returns on the empty admission and the loop asks again on its schedule. Only no answer at all is asked for
            // again here, on the Config pipeline, until the token ends the wait; that or any other failure ends the start.
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stoppingConfig.Token);
            ZabbixProxyConfiguration? pulled = await ZabbixPipelineExecution.ExecuteAsync<ZabbixProxyConfiguration?>(running.Config, ProxyConfig, async token =>
            {
                try
                {
                    return await PullOnceAsync(running.Uplink, token).ConfigureAwait(false);
                }
                catch (ZabbixProxyRefusedException refusal)
                {
                    refused = refusal;                                                      // logged by the uplink, with the server's words
                    return null;
                }
            }, linked.Token).ConfigureAwait(false);
            if (pulled is not null) await AdmitAsync(running.Uplink, pulled, linked.Token).ConfigureAwait(false);
        }
        _pullingConfig = ZabbixProxyPaging.RunAsync("configuration", stopping => PullConfigLoopAsync(running, pullFirst: !waited || refused is not null, refused, stopping), _logger, Name, _stoppingConfig.Token);
        _uploading = ZabbixProxyPaging.RunAsync("upload", stopping => UploadLoopAsync(running, stopping), _logger, Name, _stoppingUpload.Token);
    }

    private protected override Task OnStartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private protected override async Task OnStoppingAsync(CancellationToken cancellationToken)
    {
        if (_running?.Trapper is { } trapper) await trapper.OnStoppingAsync(cancellationToken).ConfigureAwait(false);   // no more values arrive
        await _stoppingConfig.CancelAsync().ConfigureAwait(false);
    }

    private protected override async Task OnStopAsync(CancellationToken cancellationToken)
    {
        if (_running?.Trapper is { } trapper) await trapper.OnStopAsync(cancellationToken).ConfigureAwait(false);
        // A task still running is cancelled and the queued ones are dropped, as a stopping proxy's task manager does; what
        // finished is in the task results store, which the drain below uploads.
        if (_taskRunner is { } tasks) await tasks.StopAsync(cancellationToken).ConfigureAwait(false);
        _stores?.Complete();
        // The configuration is no longer pulled: a proxy that never had one can't send the history an earlier process left, which
        // stays in its durable store, and doesn't wait for it.
        bool sendable = !ReferenceEquals(Configuration, ZabbixProxyConfiguration.Empty) || _stores?.AnyPendingBesideHistory() == true;
        // A durable store keeps the history too, and what the other stores hold is found or announced again, so the proxy waits
        // for a server that answers only: one that is away would hold the stop for the whole window, and what a hybrid store
        // has in memory is on disk only once the stop has disposed of it. A container's engine may kill it sooner than that.
        _drainEndsAtFailure = _stores?.History.IsDurable == true;
        if (_drainEndsAtFailure && _uploadFailing) sendable = false;
        try { await _uploading.WaitAsync(sendable ? Options.DrainTimeout : TimeSpan.Zero, Time, cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            await _stoppingUpload.CancelAsync().ConfigureAwait(false);                    // the drain window passed
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await _stoppingUpload.CancelAsync().ConfigureAwait(false);                    // the host gave up waiting
        }
        await _uploading.ConfigureAwait(false);
        await _pullingConfig.ConfigureAwait(false);
    }

    private protected override async Task OnStoppedAsync(CancellationToken cancellationToken)
    {
        if (_running?.Trapper is { } trapper) await trapper.OnStoppedAsync(cancellationToken).ConfigureAwait(false);
        if (Interlocked.Exchange(ref _stores, null) is not { } stores) return;
        ZabbixProxyPaging.ReportLost(stores, Status, _logger, Name, Time);
        await stores.DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc/>
#pragma warning disable IDE1006 // DisposeAsyncCore is the name the dispose pattern gives this method
    protected override async ValueTask DisposeAsyncCore()
#pragma warning restore IDE1006
    {
        if (IsKept) return;                                          // shared: its container releases it
        await base.DisposeAsyncCore().ConfigureAwait(false);          // stops a running component first, so it drains
        if (Interlocked.Exchange(ref _released, true)) return;
        await _stoppingConfig.CancelAsync().ConfigureAwait(false);
        await _stoppingUpload.CancelAsync().ConfigureAwait(false);
        if (_taskRunner is not null) await _taskRunner.DisposeAsync().ConfigureAwait(false);
        if (_trapper is not null) await _trapper.DisposeAsync().ConfigureAwait(false);
        if (_stores is not null) await _stores.DisposeAsync().ConfigureAwait(false);
        Interlocked.Exchange(ref _link, null)?.Dispose();
        if (_pipelines is not null) await _pipelines.DisposeAsync().ConfigureAwait(false);
        _telemetry.Dispose();
        _stoppingConfig.Dispose();
        _stoppingUpload.Dispose();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (IsKept) return;                                          // shared: its container releases it
        if (disposing && !Interlocked.Exchange(ref _released, true))
        {
            _stoppingConfig.Cancel();
            _stoppingUpload.Cancel();
            _taskRunner?.Dispose();                                                     // cancels a running task; the queued ones are dropped
            _trapper?.Dispose();
            _stores?.Dispose();
            Interlocked.Exchange(ref _link, null)?.Dispose();
            _pipelines?.Dispose();
            _telemetry.Dispose();
            _stoppingConfig.Dispose();
            _stoppingUpload.Dispose();
        }
        base.Dispose(disposing);
    }


    private ValueTask<ReadOnlyMemory<byte>> HandleAsync(ZabbixProxyStores stores, ZabbixProxyStatisticsCallback? onStatistics, ZabbixProxyQueueCallback? onQueue, ZabbixRequest request,
        CancellationToken cancellationToken)
    {
        string kind = ZabbixProxyPaging.KindOf(request.Payload);
        return kind switch
        {
            "active checks" => ZabbixProxyPaging.ActiveChecksAsync(request, Configuration, _agents, stores.Autoregistration, cancellationToken),
            ZabbixProxyPaging.Heartbeat => ValueTask.FromResult(ZabbixProxyPaging.TakeHeartbeat(request, Configuration, _agents)),
            "zabbix.stats" => ZabbixProxyPaging.StatsAsync(request, onStatistics, onQueue, _logger, Name, cancellationToken),
            _ => ZabbixProxyPaging.TrapAsync(request, kind, Admission, _agents, stores.History, Name, Time, Loggers, _meters, _logger, _telemetry, cancellationToken),
        };
    }

    // ----- configuration --------------------------------------------------------------------------------------------

    /// <summary>
    /// How long a <c>proxy config</c> exchange may take once its node is connected: <see cref="ZabbixProxyUplink.ConfigurationTimeout"/>,
    /// upstream's 600 seconds. The connect and the handshake keep the connection's <see cref="ZabbixConnectionOptions.Timeout"/>.
    /// </summary>
    internal static TimeSpan ConfigExchangeTimeout => ZabbixProxyUplink.ConfigurationTimeout;

    // The configuration loop. Its first turn, at once, is the first configuration unless the start already has it; a
    // failed turn backs off on the Config pipeline from the first delay, as every later turn does, rather than waiting for a
    // tick. A refusal the start's wait ended with is that turn's first attempt: the loop backs off from it.
    private async Task PullConfigLoopAsync(Running running, bool pullFirst, Exception? refused, CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(Options.ConfigurationInterval, Time);
        if (pullFirst) await PullConfigAsync(running, refused, stopping).ConfigureAwait(false);
        while (await timer.WaitForNextTickAsync(stopping).ConfigureAwait(false))
        {
            await PullConfigAsync(running, failed: null, stopping).ConfigureAwait(false);
            if (Options.ConfigurationInterval != timer.Period) timer.Period = Options.ConfigurationInterval;   // a change takes effect from the next pull
        }
    }

    // One configuration through the Config pipeline, which pulls again after a failure or a refusal, with backoff, until the
    // server answers; `failed` is a refusal that already happened, the start's. The held configuration stays meanwhile.
    private async Task PullConfigAsync(Running running, Exception? failed, CancellationToken cancellationToken)
    {
        ZabbixProxyUplink uplink = running.Uplink;
        ZabbixProxyConfiguration pulled;
        try
        {
            pulled = await ZabbixPipelineExecution.ExecuteAsync(running.Config, ProxyConfig, token => PullOnceAsync(uplink, token), cancellationToken, replay: failed).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            if (!ZabbixProxyPaging.IsTransient(failure, cancellationToken)) throw;
            return;                                                                         // the retries stopped: each pull was logged
        }
        await AdmitAsync(uplink, pulled, cancellationToken).ConfigureAwait(false);
    }

    // One pull: a refusal is logged (7002) with the server's words by the uplink, and any other failure here, once each. A
    // refusal is also the status's LastRefusal, in the words the log gives it, until a configuration is admitted.
    private async ValueTask<ZabbixProxyConfiguration> PullOnceAsync(ZabbixProxyUplink uplink, CancellationToken cancellationToken)
    {
        ZabbixProxyConfiguration held = Admission.Configuration;
        try
        {
            ZabbixProxyConfiguration pulled = await uplink.GetConfigurationAsync(held, cancellationToken).ConfigureAwait(false);
            _agents.Redirects.Online();
            return pulled;
        }
        catch (ZabbixProxyRefusedException refusal)
        {
            // A refusal without a request is the server's silence, which the uplink explains (ZabbixProxyUplink.NoAnswer).
            Status.Refused(refusal.Info ?? (refusal.Request is null ? ZabbixProxyUplink.NoAnswer(Options.HostName ?? Name) : "no reason given"));
            throw;
        }
        catch (Exception failure) when (failure is not ZabbixProxyRefusedException && ZabbixProxyPaging.IsTransient(failure, cancellationToken))
        {
            ProxyLog.ProxyConfigPullFailed(_logger, Name, held.ConfigurationRevision, failure);   // the held configuration stays
            throw;
        }
    }

    // The admission rule for the configuration pulled: built for one the server handed over, and for the one held its names
    // looked up again, so a name looked up while DNS was down doesn't stay unresolved until the configuration changes; a
    // lookup that fails keeps the addresses the last one found, and a failure of anything else keeps the rule held.
    private async Task AdmitAsync(ZabbixProxyUplink uplink, ZabbixProxyConfiguration pulled, CancellationToken cancellationToken)
    {
        ZabbixProxyAdmission held = Admission;
        try
        {
            Volatile.Write(ref _admission, await held.NextAsync(pulled, uplink.ProtocolVersion, Options.Resolve, cancellationToken).ConfigureAwait(false));
            _agents.Configured(pulled);
            Status.Configured(Time.GetUtcNow());                                            // the health check stops waiting for it
        }
        catch (Exception failure) when (ZabbixProxyPaging.IsTransient(failure, cancellationToken))
        {
            ProxyLog.ProxyConfigPullFailed(_logger, Name, held.Configuration.ConfigurationRevision, failure);
        }
    }

    // ----- history, discovery, auto-registration, interface availability, tasks -----------------------------------------

    private async Task UploadLoopAsync(Running running, CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(Options.DataInterval, Time);
        ZabbixStore<ZabbixValue> store = running.Stores.History;
        ZabbixProxyDataSender sender = running.Sender;
        ZabbixProxyDataSender.Exchange upload = async (page, more, delay, cancellation) =>
        {
            ZabbixProxyResponse answer = await running.Uplink.SendAsync(page, more, delay, cancellation).ConfigureAwait(false);
            if (answer.IsSuccess) _agents.Redirects.Online();
            return answer;
        };
        // PeriodicTimer allows exactly one outstanding WaitForNextTickAsync at a time: a second call while one is still
        // pending throws. `tick` is the single call in flight, shared between the "nothing leased yet" wait below and the
        // "wait for the next turn" wait at the loop's end, and is never discarded uncompleted. `waiting` (the store's own
        // SingleReader signal) needs the same discipline: a `tick` that keeps winning (an idle proxy's beat every interval)
        // would otherwise call `store.WaitToLeaseAsync` fresh every iteration, leaving two outstanding reads on a
        // SingleReader channel, which hangs inside the channel's own lock rather than throwing. So `waiting` is cached like `tick` and only replaced once awaited to completion.
        Task<bool>? tick = null;
        Task<bool>? waiting = null;
        while (true)
        {
            bool beat = false;                                                          // a page with nothing to upload: for the server's tasks
            if (!sender.AnyLeased && !AnyPending())
            {
                // The history store's own signal, raced against the data cadence: a proxy that only ever writes the
                // other kinds (never history) would otherwise wait on a channel that never signals.
                tick ??= timer.WaitForNextTickAsync(stopping).AsTask();
                waiting ??= store.WaitToLeaseAsync(stopping).AsTask();
                Task first = await Task.WhenAny(waiting, tick).ConfigureAwait(false);
                if (first == tick)
                {
                    if (!await tick.ConfigureAwait(false)) return;                          // the timer was disposed: stopping
                    tick = null;
                    // Nothing new to upload: a page all the same, empty when the providers give nothing, as datasender.c
                    // sends one every interval, since the server hands its tasks (remote commands) to a proxy only in its
                    // reply to proxy data. A registered provider is asked for that page, and gives nothing as often as not.
                    beat = !AnyPending();
                }
                else
                {
                    bool leaseAvailable = await waiting.ConfigureAwait(false);
                    waiting = null;
                    // History complete (the host is stopping), drained, nothing else waiting: a registered provider computes a
                    // page at send time and holds nothing, so it does not keep a stopping proxy's loop alive.
                    if (!leaseAvailable && !AnyPending()) return;
                }
            }
            bool sendAgainNow = false;
            try
            {
                // A turn that fails goes again through the Upload pipeline, with the same pages and ids.
                sendAgainNow = await ZabbixPipelineExecution.ExecuteAsync(running.Upload, ProxyData, token => TurnAsync(sender, upload, beat, token), stopping).ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                // The retries stopped (a ShouldHandle said so): each turn was logged, and the pages stay leased with their ids.
                if (!ZabbixProxyPaging.IsTransient(failure, stopping)) throw;
            }
            if (beat) continue;                                                         // the loop's top waits for the next tick
            if (!sendAgainNow)
            {
                tick ??= timer.WaitForNextTickAsync(stopping).AsTask();
                if (!await tick.ConfigureAwait(false)) return;
                tick = null;
            }
        }

        bool AnyPending() => running.Stores.AnyPending();
    }

    // One turn (with `beat`, one exchange, sent even when the page is empty): a failure is logged here, once each, and
    // thrown, so the pipeline backs off from it.
    private async ValueTask<bool> TurnAsync(ZabbixProxyDataSender sender, ZabbixProxyDataSender.Exchange upload, bool beat, CancellationToken cancellationToken)
    {
        try
        {
            bool more = false;
            if (beat) await sender.PullAsync(upload, cancellationToken).ConfigureAwait(false);
            else more = await sender.TurnAsync(upload, cancellationToken).ConfigureAwait(false);
            // The server answered: a page still leased is one it refused, and in a stop, when no more values come, what is left
            // is what it takes none of now (its uploads are disabled while its history cache is full).
            _uploadFailing = sender.AnyLeased || (_drainEndsAtFailure && !more && _stores?.History.TryPeek(out _) == true);
            if (_drainEndsAtFailure && _uploadFailing) await _stoppingUpload.CancelAsync().ConfigureAwait(false);
            return more;
        }
        catch (Exception failure) when (ZabbixProxyPaging.IsTransient(failure, cancellationToken))
        {
            ProxyLog.ProxyUploadFailed(_logger, Name, sender.HistoryLeased, failure);       // the pages stay leased, with their ids
            _uploadFailing = true;
            if (_drainEndsAtFailure) await _stoppingUpload.CancelAsync().ConfigureAwait(false);
            throw;
        }
    }

    // The requests that name the pipelines' executions (their operation keys).
    private const string ProxyConfig = "proxy config";
    private const string ProxyData = "proxy data";

    // What StartingAsync builds, handed to the loops it starts: nothing after start reads a field that might not be set.
    private sealed record Running(ZabbixProxyStores Stores, ZabbixProxyUplink Uplink, ZabbixListener? Trapper, ZabbixProxyDataSender Sender, IReadOnlyList<ZabbixProxyDataCallback> Providers,
        ResiliencePipeline Config, ResiliencePipeline Upload);
}
