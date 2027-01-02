// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.Hosting;
using Community.Zabbix.Listening;
using Community.Zabbix.Proxy;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix;

/// <summary>
/// Hosts a passive proxy: the server connects to it, and each visit is a conversation on its own connection.
/// </summary>
/// <remarks>
/// One listener answers (<c>proxypoller.c</c>, <c>trapper_proxy.c</c>, <c>proxyconfigwrite.c</c>):
/// <list type="bullet">
/// <item><c>proxy config</c>: the revisions held out, the configuration in, merged, then <c>success</c>;</item>
/// <item><c>proxy data</c>: a page leased from the store out; only the server's <c>success</c> acknowledges it, and an
/// unacknowledged page is the next pull's with the same ids, so the server's <c>last_id</c> de-duplicates it. The turn is the
/// one the active proxy runs, one exchange per pull: a refused page is taken
/// apart over the next pulls and <c>upload: disabled</c> holds the pages until a pull's empty probe is taken;</item>
/// <item><c>proxy tasks</c>: the task results, version and clock out, the server's
/// tasks in;</item>
/// <item><c>sender data</c> / <c>agent data</c>: the trapper, admitting by Zabbix's rules (<see cref="ZabbixProxyAdmission"/>).</item>
/// </list>
/// A failed pull keeps its page leased in memory for the next pull rather than calling <see cref="ZabbixStore{T}.Release"/>:
/// the next pull maps it again against the configuration it holds then, and may lease more into it while the page has room,
/// and the server's <c>last_id</c> drops what it already took, since each value keeps the id it went with.
/// <para><see cref="CreateBuilder"/> builds one, and <c>AddZabbixPassiveProxy</c> registers one in an application's host,
/// with the same verbs (<see cref="ZabbixPassiveProxyBuilderExtensions"/>, <see cref="ZabbixProxyBuilderExtensions"/>, the
/// store's and the listener's). A proxy constructed directly reads its <see cref="Options"/> when it starts.</para>
/// <para>
/// Any thread may start, stop or read the proxy; set its <see cref="Options"/> before it starts.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using ZabbixPassiveProxy proxy = ZabbixPassiveProxy.CreateBuilder("proxy-dmz")
///     .WithVersion("7.4")
///     .AllowServer(IPAddress.Parse("10.0.0.5"))
///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
///     .Build();
/// await proxy.StartAsync();
/// </code>
/// </example>
public class ZabbixPassiveProxy : ZabbixComponent
{
    private bool _released;
    private readonly Func<ZabbixStorePolicy<ZabbixValue>, ILoggerFactory, TimeProvider, IMeterFactory?, ZabbixStore<ZabbixValue>>? _history;
    private readonly IConnectionListenerFactory? _transport;
    private readonly ILogger _logger;
    private readonly IMeterFactory? _meters;
    private readonly ZabbixProxyTelemetry _telemetry;
    private readonly ZabbixProxyAgents _agents;                         // what is held of the agents that report here
    // A session per process, as the upstream proxy's token: 32 hex digits, the only length the server accepts.
    private readonly string _session = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    private readonly ZabbixProxyHistoryIds _ids = new();                                   // the session's history ids, rising
    private ZabbixProxyAdmission _admission = ZabbixProxyAdmission.Empty;
    private ZabbixProxyStores? _stores;
    private ZabbixAllowedPeers? _servers;                                                 // who may send the server's requests (Options.Server)
    private ZabbixProxyTaskRunner? _taskRunner;                                            // runs the server's tasks apart from its pulls

    /// <summary>Completes when every task the server handed back so far has run and its result is stored; for tests.</summary>
    internal Task TasksIdleAsync() => _taskRunner?.IdleAsync() ?? Task.CompletedTask;

    private ZabbixProxyDataSender? _sender;
    private ZabbixListener? _listener;
    // The server pulls one page at a time; a second pull waits for the first, as upstream's LOCK_PROXY_HISTORY makes it.
    // The queue is bounded: a server pulls one page at a time, so more than a handful waiting is not a server; past it a
    // pull is closed unanswered (the server tries again on its next ProxyDataFrequency tick).
    private readonly ConcurrencyLimiter _paging = new(new ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = MaxPullsWaiting, QueueProcessingOrder = QueueProcessingOrder.OldestFirst });

    /// <summary>How many <c>proxy data</c> or <c>proxy tasks</c> pulls may wait for the one in progress.</summary>
    internal const int MaxPullsWaiting = 16;
    // What the builder's OnConfiguration, OnStatistics and OnQueue gave, read with the rest of the options at start.
    private ZabbixPassiveProxyConfigurationCallback? _onConfiguration;
    private ZabbixProxyStatisticsCallback? _onStatistics;
    private ZabbixProxyQueueCallback? _onQueue;
    private bool _configuring;

    /// <summary>A proxy to set up through <see cref="Options"/>; <see cref="ZabbixProxyOptions.Name"/> is required by the start.</summary>
    public ZabbixPassiveProxy()
        : this(new ZabbixProxyOptions())
    {
    }

    /// <summary>A proxy as <paramref name="options"/> says.</summary>
    /// <param name="options">The proxy's options, read when it starts; <see cref="ZabbixProxyOptions.Name"/> is required by the start.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ZabbixPassiveProxy(ZabbixProxyOptions options)
        : this(options, null, null, null)
    {
    }

    /// <summary>A proxy as <paramref name="options"/> says, with the application's logging, clock and meters.</summary>
    /// <param name="options">The proxy's options, read when it starts; <see cref="ZabbixProxyOptions.Name"/> is required by the start.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock; the system's when <see langword="null"/>.</param>
    /// <param name="meters">The meter factory to count with; the proxy owns its meter when <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ZabbixPassiveProxy(ZabbixProxyOptions options, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(null, options, null, null, loggers, time, meters)
    {
    }

    // Over a transport a test gave it.
    internal ZabbixPassiveProxy(string? name, ZabbixProxyOptions options, IConnectionListenerFactory transport, ILoggerFactory loggers, TimeProvider time, IMeterFactory? meters = null)
        : this(name, options, history: null, transport, loggers, time, meters)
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
    internal ZabbixPassiveProxy(string? name, ZabbixProxyOptions options, Func<ZabbixStorePolicy<ZabbixValue>, ILoggerFactory, TimeProvider, IMeterFactory?, ZabbixStore<ZabbixValue>>? history,
        IConnectionListenerFactory? transport, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : base(name, loggers, time)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        _history = history;
        _transport = transport;
        _logger = Loggers.CreateLogger<ZabbixPassiveProxy>();
        _meters = meters;
        _telemetry = new ZabbixProxyTelemetry(meters, Time);
        _agents = new ZabbixProxyAgents(() => Options.HostName ?? Name, Time, new ZabbixProxyNameLookup(Time));
        Status = new ZabbixComponentStatus(Name);
    }

    /// <summary>
    /// Starts a builder for the passive proxy named <paramref name="name"/>: the server's version, who may reach it, its store,
    /// what answers the server's requests, and its logging.
    /// </summary>
    /// <param name="name">The proxy's name as the server knows it.</param>
    /// <returns>A builder whose <see cref="ZabbixPassiveProxyBuilder.Build"/> returns the proxy.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// await using ZabbixPassiveProxy proxy = ZabbixPassiveProxy.CreateBuilder("proxy-dmz")
    ///     .WithVersion("7.4")
    ///     .AllowServer(IPAddress.Parse("10.0.0.5"))
    ///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    ///     .WithPsk("proxy-dmz", key)
    ///     .Build();
    /// </code>
    /// </example>
    public static ZabbixPassiveProxyBuilder CreateBuilder(string name) => new(name);

    private ZabbixComponentVersion ProtocolVersion => Options.ProtocolVersion;

    /// <summary>What the proxy reads when it starts.</summary>
    public ZabbixProxyOptions Options { get; }

    /// <inheritdoc/>
    private protected override string DefaultName => Options.Name ?? string.Empty;

    /// <inheritdoc/>
    private protected override void CheckReady()
    {
        if (string.IsNullOrWhiteSpace(Name)) throw new InvalidOperationException("The proxy cannot start without a name: set Options.Name to its name as the server knows it.");
        if (Options.Version is null) throw new InvalidOperationException($"Passive proxy '{Name}': {ZabbixProxyOptions.PassiveVersionRequired}");
        // The server reaches a passive proxy on its trapper, so it opens it whatever UseTrapper says.
        ZabbixOptionsCheck.RequireValid(Name, Options, new ZabbixProxyOptionsValidator(passive: true), new ZabbixProxyProtocolValidator());
    }

    /// <summary>The session the server de-duplicates this process's pages on.</summary>
    public string Session => _session;

    /// <summary>The configuration held now.</summary>
    public ZabbixProxyConfiguration Configuration => Volatile.Read(ref _admission).Configuration;

    /// <summary>The admission rule in force.</summary>
    public ZabbixProxyAdmission Admission => Volatile.Read(ref _admission);

    /// <summary>The listener; <see langword="null"/> before start.</summary>
    public ZabbixListener? Listener => _listener;

    /// <summary>
    /// Gets the end points the proxy accepts the server's connections on, once it has started: with port 0 in
    /// <see cref="ZabbixListenerOptions.Port"/>, the port the system chose. Empty before the start and after the stop.
    /// </summary>
    public IReadOnlyList<System.Net.EndPoint> LocalEndPoints => Listener?.LocalEndPoints ?? [];

    /// <summary>The store; <see langword="null"/> before start and after stop.</summary>
    public ZabbixStore<ZabbixValue>? Store => _stores?.History;

    /// <summary>Where a caller writes discovery check results to be sent as <c>discovery data</c>; <see langword="null"/> before start and after stop.</summary>
    public ZabbixStore<ZabbixProxyDiscoveryItem>? DiscoveryStore => _stores?.Discovery;

    /// <summary>Where a caller writes unknown active-agent hosts to be sent as <c>auto registration</c>; <see langword="null"/> before start and after stop.</summary>
    public ZabbixStore<ZabbixProxyAutoregistrationItem>? AutoregistrationStore => _stores?.Autoregistration;

    /// <summary>Where a caller writes interface availability changes to be sent as <c>interface availability</c>; <see langword="null"/> before start and after stop.</summary>
    public ZabbixStore<ZabbixProxyAvailabilityItem>? AvailabilityStore => _stores?.Availability;

    /// <summary>Where a caller writes task results to be sent as <c>tasks</c>; <see langword="null"/> before start and after stop.</summary>
    public ZabbixStore<ZabbixProxyTaskResult>? TasksStore => _stores?.Tasks;

    /// <summary>Whether the server has disabled uploads and the proxy is holding its history.</summary>
    public bool IsHeld => _sender?.IsHeld ?? false;

    /// <summary>What the proxy is doing: its store, the pages the server took and its faults, as an active proxy reports them.</summary>
    public ZabbixComponentStatus Status { get; private set; }

    private protected override Task OnStartingAsync(CancellationToken cancellationToken) => PrepareAsync(cancellationToken);

    private async Task<ZabbixListener> PrepareAsync(CancellationToken cancellationToken)
    {
        if (_listener is { } prepared) return prepared;
        // Validated at start; without one (a start that skipped the check), no peer is the server and its requests fail.
        _servers = ZabbixAllowedPeers.TryParse(Options.Server, null, out ZabbixAllowedPeers? servers) ? servers : null;
        ZabbixStorePolicy<ZabbixValue> policy = Options.StoragePolicy(value => Admission.Knows(value));
        ZabbixProxyStores stores = ZabbixProxyStores.Create(Name, Options, _history, policy, Loggers, _meters, Time);
        _stores = stores;
        await stores.History.OpenAtStartAsync(cancellationToken).ConfigureAwait(false);
        // What the builder's AddProvider, OnTask, OnConfiguration, OnStatistics and OnQueue gave, read with the rest of the options at start.
        IReadOnlyList<ZabbixProxyDataCallback> providers = [.. Options.Providers];
        ZabbixProxyTaskCallback? onTask = Options.TaskHandler;
        _onConfiguration = Options.ConfigurationHandler;
        _onStatistics = Options.StatisticsHandler;
        _onQueue = Options.QueueHandler;
        Status = new ZabbixComponentStatus(Name);
        Status.Attach(stores.History);
        // A remote command runs apart from the pull that brought it: inline, the server connection's deadline would cut it off.
        var taskRunner = new ZabbixProxyTaskRunner(Name, () => onTask, stores.Tasks, _logger, Time);
        _taskRunner = taskRunner;
        var sender = new ZabbixProxyDataSender(Name, stores, Options.PageSize, () => Configuration, () => providers, taskRunner, _telemetry, _logger, Time, Status, _agents);
        _sender = sender;
        // The stores are handed to the conversation, never read back from a field that stop may have cleared.
        _listener = new ZabbixListener(Options.Trapper, (conversation, cancellation) => ConverseAsync(stores, sender, conversation, cancellation), _transport ?? ZabbixSocketTransport.Create(Loggers), Loggers,
            Time, _meters)
        {
            Owner = $"the passive proxy '{Name}'",
            ConfiguredPsks = new ZabbixProxyPskSource(() => Configuration),
        };
        ZabbixListener listener = _listener;
        await listener.OnStartingAsync(cancellationToken).ConfigureAwait(false);
        return listener;
    }

    private protected override async Task OnStartAsync(CancellationToken cancellationToken)
    {
        ZabbixListener listener = await PrepareAsync(cancellationToken).ConfigureAwait(false);
        await listener.OnStartAsync(cancellationToken).ConfigureAwait(false);
    }

    private protected override Task OnStartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private protected override Task OnStoppingAsync(CancellationToken cancellationToken) => _listener?.OnStoppingAsync(cancellationToken) ?? Task.CompletedTask;

    private protected override async Task OnStopAsync(CancellationToken cancellationToken)
    {
        if (_listener is not null) await _listener.OnStopAsync(cancellationToken).ConfigureAwait(false);
        if (_taskRunner is { } tasks) await tasks.StopAsync(cancellationToken).ConfigureAwait(false);   // the running task cancelled, the queued dropped
        _stores?.Complete();
    }

    private protected override async Task OnStoppedAsync(CancellationToken cancellationToken)
    {
        if (_listener is not null) await _listener.OnStoppedAsync(cancellationToken).ConfigureAwait(false);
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
        if (_taskRunner is not null) await _taskRunner.DisposeAsync().ConfigureAwait(false);
        if (_listener is not null) await _listener.DisposeAsync().ConfigureAwait(false);
        if (_stores is not null) await _stores.DisposeAsync().ConfigureAwait(false);
        await _paging.DisposeAsync().ConfigureAwait(false);
        _telemetry.Dispose();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (IsKept) return;                                          // shared: its container releases it
        if (disposing && !Interlocked.Exchange(ref _released, true))
        {
            _taskRunner?.Dispose();                                                     // cancels a running task; the queued ones are dropped
            _listener?.Dispose();
            _stores?.Dispose();
            _paging.Dispose();
            _telemetry.Dispose();
        }
        base.Dispose(disposing);
    }


    /// <summary>
    /// How long the server may ask for tasks without ever sending the configuration before the proxy says so: three of
    /// the server's default <c>ProxyConfigFrequency</c> (10 seconds).
    /// </summary>
    internal static TimeSpan NeverConfiguredAfter { get; } = TimeSpan.FromSeconds(30);

    // No message of the protocol tells a passive proxy the server's version, and a server sends the configuration only to
    // a proxy of its own major.minor (proxypoller.c: proxy_send_configuration needs ZBX_PROXY_VERSION_CURRENT), while it
    // goes on asking any proxy for tasks. So a proxy announcing another version is never configured and is told nothing:
    // tasks asked for, for a while, and no configuration ever, is the one sign of it, and it is said once, at Warning.
    private void WarnWhenNeverConfigured()
    {
        if (Volatile.Read(ref _configAsked) || Volatile.Read(ref _neverConfiguredSaid)) return;
        long first = Interlocked.CompareExchange(ref _firstTasksAsked, Math.Max(1, Time.GetTimestamp()), 0);   // 0 is "not asked yet"
        if (first == 0 || Time.GetElapsedTime(first) < NeverConfiguredAfter) return;
        if (Interlocked.Exchange(ref _neverConfiguredSaid, true)) return;
        ProxyLog.ProxyNeverConfigured(_logger, Name, Options.Version ?? ZabbixProxyProtocol.DefaultVersion, (int)NeverConfiguredAfter.TotalSeconds);
    }

    private bool _configAsked;
    private bool _neverConfiguredSaid;
    private long _firstTasksAsked;

    private async ValueTask ConverseAsync(ZabbixProxyStores stores, ZabbixProxyDataSender sender, ZabbixConversationContext conversation, CancellationToken cancellationToken)
    {
        string kind = ZabbixProxyPaging.KindOf(conversation.Request.Payload);
        // The server's own requests come from its addresses only, as upstream's passive proxy checks them against its
        // Server= line (check_access_passive_proxy): an agent or a sender the trapper admits could otherwise take the
        // history the server never saw, or push a configuration that empties the proxy.
        // One that holds only a host's key, which the configuration gave, is that host wherever it connects from.
        if (kind is "proxy config" or "proxy data" or "proxy tasks"
            && (conversation.Request.Security.IsConfiguredPsk || !await FromServerAsync(conversation.Request.Peer, cancellationToken).ConfigureAwait(false)))
        {
            ProxyLog.ProxyServerRequestRefused(_logger, Name, kind, conversation.Request.Peer?.ToString() ?? ListenerLog.UnknownPeer);
            await conversation.WriteAsync(Failed($"{kind} is answered to the proxy's server only"), cancellationToken).ConfigureAwait(false);
            return;
        }
        if (kind is "proxy config" or "proxy data" or "proxy tasks") _agents.Redirects.Online();
        switch (kind)
        {
            case "proxy config":
                Volatile.Write(ref _configAsked, true);
                await ConfigureAsync(conversation, cancellationToken).ConfigureAwait(false);
                break;
            case "proxy data":
                await PageAsync(sender, conversation, cancellationToken).ConfigureAwait(false);
                break;
            case "proxy tasks":
                await TasksAsync(sender, conversation, cancellationToken).ConfigureAwait(false);
                WarnWhenNeverConfigured();
                break;
            case "active checks":
                await conversation.WriteAsync(await ZabbixProxyPaging.ActiveChecksAsync(conversation.Request, Configuration, _agents, stores.Autoregistration, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                break;
            case ZabbixProxyPaging.Heartbeat:
                // No reply, as upstream's trapper gives none, but to a host another proxy of the group monitors.
                if (ZabbixProxyPaging.TakeHeartbeat(conversation.Request, Configuration, _agents) is { IsEmpty: false } elsewhere)
                    await conversation.WriteAsync(elsewhere, cancellationToken).ConfigureAwait(false);
                break;
            case "zabbix.stats":
                await conversation.WriteAsync(await ZabbixProxyPaging.StatsAsync(conversation.Request, _onStatistics, _onQueue, _logger, Name, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                break;
            default:
                ReadOnlyMemory<byte> reply = await ZabbixProxyPaging.TrapAsync(conversation.Request, kind, Admission, _agents, stores.History, Name, Time, Loggers, _meters, _logger, _telemetry, cancellationToken).ConfigureAwait(false);
                if (reply.Length > 0) await conversation.WriteAsync(reply, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    // ----- proxy config: revisions out, configuration in, success out ---------------------------------------------------

    private async ValueTask ConfigureAsync(ZabbixConversationContext conversation, CancellationToken cancellationToken)
    {
        string? peer = conversation.Request.Peer?.ToString();
        if (Interlocked.Exchange(ref _configuring, true))
        {
            await conversation.WriteAsync(Failed("configuration sync is already in progress"), cancellationToken).ConfigureAwait(false);   // proxyconfigwrite.c's answer
            return;
        }
        // The server builds and sends a configuration that may be tens of megabytes, and the handler and the name lookups
        // follow: the conversation takes as long as the active proxy's config exchange, not the connection's timeout.
        conversation.ExtendDeadline(ZabbixProxyUplink.ConfigurationTimeout);
        ZabbixOperation operation = _telemetry.StartConfig(Name, passive: true, conversation.Request.Peer);
        ZabbixProxyAdmission? unchanged = null;                                             // the rule held, when the server pushed what it holds
        try
        {
            ZabbixProxyAdmission held = Admission;
            string version = ProtocolVersion.ToString();
            var state = new ZabbixProxyConfigurationState(version, _session, held.Configuration.ConfigurationRevision, 0, held.Configuration.HostmapRevision is 0 ? null : held.Configuration.HostmapRevision);
            await conversation.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(state, ZabbixProxyJson.Default.ZabbixProxyConfigurationState), cancellationToken).ConfigureAwait(false);

            ReadOnlyMemory<byte> frame = await conversation.ReadLargeAsync(cancellationToken).ConfigureAwait(false);   // zbx_tcp_recv_ext(…, ZBX_TCP_LARGE)
            ZabbixProxyConfiguration merged;
            bool fullSync;
            try
            {
                using JsonDocument document = JsonDocument.Parse(frame);
                merged = held.Configuration.MergeAt(document.RootElement, Time);
                fullSync = ZabbixProxyConfiguration.IsFullSync(document.RootElement);
            }
            catch (JsonException invalid)
            {
                // Logged before the reply is written: a test (or a dashboard tailing the log) that observes the "failed"
                // ack over the wire must already be able to see why (no race between the peer's own
                // observation and the log it is waiting on).
                ProxyLog.ProxyConversationFailed(_logger, Name, "proxy config", peer, $"the configuration is not valid: {invalid.Message}", invalid);
                await conversation.WriteAsync(Failed(invalid.Message), cancellationToken).ConfigureAwait(false);
                _telemetry.Finish(operation, invalid);
                return;
            }
            if (!ReferenceEquals(merged, held.Configuration))
            {
                if (_onConfiguration is { } onConfig)
                {
                    ZabbixProxyConfigurationVerdict verdict;
                    try
                    {
                        verdict = await onConfig(new ZabbixProxyConfigurationContext { Incoming = merged, Current = held.Configuration }, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception failure) when (failure is not OutOfMemoryException)
                    {
                        // The application's fault, not the server's: logged with it, and the server reads a fixed sentence and
                        // pushes again, as after a veto, while the held configuration stays.
                        ProxyLog.ProxyConfigHandlerFailed(_logger, Name, merged.ConfigurationRevision, failure);
                        await conversation.WriteAsync(Failed("the configuration handler failed"), cancellationToken).ConfigureAwait(false);
                        _telemetry.Finish(operation, failure);
                        return;
                    }
                    if (verdict.Reason is { } veto)
                    {
                        ProxyLog.ProxyConfigVetoed(_logger, Name, merged.ConfigurationRevision, veto);
                        await conversation.WriteAsync(Failed(veto), cancellationToken).ConfigureAwait(false);
                        _telemetry.Finish(operation, errorType: "vetoed");
                        return;
                    }
                }
                Volatile.Write(ref _admission, await held.NextAsync(merged, ProtocolVersion, Options.Resolve, cancellationToken).ConfigureAwait(false));
                _agents.Configured(merged);
                ProxyLog.ProxyConfigReceived(_logger, Name, merged.ConfigurationRevision, fullSync, merged.Hosts.Count, merged.Items.Count);
            }
            else
            {
                unchanged = held;
            }
            await conversation.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new ZabbixProxyResponse("success", null, uploadDisabled: false, ProtocolVersion.ToVersion(), null), ZabbixProxyJson.Default.ZabbixProxyResponse), cancellationToken).ConfigureAwait(false);
            _telemetry.Finish(operation, spanOnly: ZabbixProxyTelemetry.Revision(merged.ConfigurationRevision));
        }
        catch (Exception failure) when (ZabbixProxyPaging.IsTransient(failure, cancellationToken))
        {
            ProxyLog.ProxyConversationFailed(_logger, Name, "proxy config", peer, ZabbixErrorType.Of(failure), failure);
            _telemetry.Finish(operation, failure);
        }
        catch (Exception failure)
        {
            _telemetry.Finish(operation, failure);                                          // a defect: the listener logs it
            throw;
        }
        finally
        {
            Volatile.Write(ref _configuring, false);
        }
        // The same configuration: its names are looked up again once the server has its answer, so a slow name never holds
        // the server's push; a push that changed the rule meanwhile keeps its own.
        if (unchanged is not null)
            Interlocked.CompareExchange(ref _admission, await unchanged.NextAsync(unchanged.Configuration, ProtocolVersion, Options.Resolve, cancellationToken).ConfigureAwait(false), unchanged);
    }

    // Whether the peer is one of the proxy's servers (Options.Server, parsed at start).
    private ValueTask<bool> FromServerAsync(EndPoint? peer, CancellationToken cancellationToken)
        => peer is IPEndPoint { Address: var address } && _servers is { } servers ? servers.ContainsAsync(address, cancellationToken) : ValueTask.FromResult(false);

    private static byte[] Failed(string info) => JsonSerializer.SerializeToUtf8Bytes(new ZabbixProxyResponse("failed", info, uploadDisabled: false, null, null), ZabbixProxyJson.Default.ZabbixProxyResponse);

    // ----- proxy data: a page out, the acknowledgement in ------------------------------------------------------------

    private async ValueTask PageAsync(ZabbixProxyDataSender sender, ZabbixConversationContext conversation, CancellationToken cancellationToken)
    {
        string? peer = conversation.Request.Peer?.ToString();
        using RateLimitLease turn = await _paging.AcquireAsync(1, cancellationToken).ConfigureAwait(false);
        if (!turn.IsAcquired)
        {
            ProxyLog.ProxyConversationFailed(_logger, Name, ZabbixProxyPaging.KindOf(conversation.Request.Payload), peer, $"more than {MaxPullsWaiting} pulls are waiting for the one in progress");
            return;
        }
        ZabbixOperation operation = _telemetry.StartData(Name, passive: true, conversation.Request.Peer);
        ZabbixProxyResponse? acknowledged = null;
        int values = 0;
        try
        {
            await sender.PullAsync(async (page, more, delay, cancellation) =>
            {
                DateTimeOffset now = Time.GetUtcNow();
                // The session's ids, rising whatever a provider gave (ZabbixProxyHistoryIds): the server drops a row at or
                // below the last id it took, as it does from an active proxy.
                IReadOnlyList<ZabbixProxyHistoryItem>? history = page.History is { Count: > 0 } rows ? _ids.Assign(rows) : null;
                var request = new ZabbixProxyDataRequest(null, null, _session, history, page.Discovery, page.Autoregistration, page.Availability, page.Tasks,
                    more ? ZabbixProxyBacklog.More : ZabbixProxyBacklog.None, ProtocolVersion.ToVersion(), now, delay > 0 ? TimeSpan.FromSeconds(delay) : null)
                {
                    HostAvailability = page.HostAvailability is { Count: > 0 } hosts ? hosts : null,
                };
                await conversation.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(request, ZabbixProxyJson.Default.ZabbixProxyDataRequest), cancellation).ConfigureAwait(false);
                ZabbixProxyResponse ack = JsonSerializer.Deserialize((await conversation.ReadAsync(cancellation).ConfigureAwait(false)).Span, ZabbixProxyJson.Default.ZabbixProxyResponse)
                    ?? throw new JsonException("The server acknowledged proxy data with null.");
                if (history is not null && ack.IsSuccess) _ids.Taken();
                values = history?.Count ?? 0;
                if (_logger.IsEnabled(LogLevel.Debug))
                    ProxyLog.ProxyDataSent(_logger, Name, values, history is [.., var last] ? last.Sequence : 0, more, ack.Response ?? "none", ack.UploadDisabled ? "disabled" : "enabled");
                acknowledged = ack;
                return ack;
            }, cancellationToken).ConfigureAwait(false);
            if (acknowledged is { IsSuccess: true }) _telemetry.Finish(operation, spanOnly: ZabbixProxyTelemetry.PageValues(values));
            else _telemetry.Finish(operation, errorType: "refused");
        }
        catch (Exception failure) when (ZabbixProxyPaging.IsTransient(failure, cancellationToken))
        {
            ProxyLog.ProxyConversationFailed(_logger, Name, "proxy data", peer, ZabbixErrorType.Of(failure), failure);   // the page stays leased for the next pull
            _telemetry.Finish(operation, failure);
        }
    }

    // ----- proxy tasks: the task results and the version out, the acknowledgement and its tasks in -------------------------

    /// <summary>
    /// Answers <c>proxy tasks</c> as <c>send_task_data</c> does (<c>trapper_proxy.c</c> 8.0:387): the results leased from the
    /// tasks store (the same lease a <c>proxy data</c> page uses, under the same turn, so a result goes out once), the
    /// version and the clock, without a session; only the server's <c>success</c> takes the results out of the store
    /// (upstream marks its tasks done only then), and the tasks the acknowledgement carries are handed to what the builder's
    /// <c>OnTask</c> gave (<c>zbx_tm_json_deserialize_tasks</c>, <c>zbx_tm_save_tasks</c>).
    /// </summary>
    private async ValueTask TasksAsync(ZabbixProxyDataSender sender, ZabbixConversationContext conversation, CancellationToken cancellationToken)
    {
        string? peer = conversation.Request.Peer?.ToString();
        using RateLimitLease turn = await _paging.AcquireAsync(1, cancellationToken).ConfigureAwait(false);
        if (!turn.IsAcquired)
        {
            ProxyLog.ProxyConversationFailed(_logger, Name, ZabbixProxyPaging.KindOf(conversation.Request.Payload), peer, $"more than {MaxPullsWaiting} pulls are waiting for the one in progress");
            return;
        }
        ZabbixOperation operation = _telemetry.StartTasks(Name, conversation.Request.Peer);
        try
        {
            ZabbixProxyResponse ack = await sender.TaskResultsAsync(async (tasks, cancellation) =>
            {
                ZabbixClock now = Time.GetUtcNow();
                var answer = new ZabbixProxyTasksAnswer(tasks, ProtocolVersion.ToString(), now.Seconds, now.Nanoseconds);
                await conversation.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(answer, ZabbixProxyJson.Default.ZabbixProxyTasksAnswer), cancellation).ConfigureAwait(false);
                return JsonSerializer.Deserialize((await conversation.ReadAsync(cancellation).ConfigureAwait(false)).Span, ZabbixProxyJson.Default.ZabbixProxyResponse)
                    ?? throw new JsonException("The server acknowledged proxy tasks with null.");
            }, cancellationToken).ConfigureAwait(false);
            if (!ack.IsSuccess) ProxyLog.ProxyConversationRefused(_logger, Name, "proxy tasks", peer, ack.Info ?? "the server did not acknowledge the task results");
            _telemetry.Finish(operation, errorType: ack.IsSuccess ? null : "refused");
        }
        catch (Exception failure) when (ZabbixProxyPaging.IsTransient(failure, cancellationToken))
        {
            ProxyLog.ProxyConversationFailed(_logger, Name, "proxy tasks", peer, ZabbixErrorType.Of(failure), failure);   // the results stay leased for the next poll
            _telemetry.Finish(operation, failure);
        }
        catch (Exception failure)
        {
            _telemetry.Finish(operation, failure);                                          // a defect: the listener logs it
            throw;
        }
    }
}
