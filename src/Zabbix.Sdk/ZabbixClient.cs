// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Represents a client of one Zabbix server, reached by one endpoint with one credential: the root of the SDK. It follows
/// the Azure client shape: immutable, thread-safe, a singleton per name, and mockable (a protected constructor and virtual
/// members). Its constructors take an address and a credential; <see cref="CreateBuilder"/> builds a client with more to set,
/// and <see cref="ZabbixClientServiceCollectionExtensions.AddZabbixClient(IServiceCollection, string)"/> registers one in an
/// application's container, with the same verbs. All three build it through the same registration, so it has the same HTTP
/// pipeline and resilience whichever way it's made.
/// </summary>
/// <remarks>
/// A client from a container, injected or returned by <see cref="IZabbixClientFactory"/>, is shared: the container owns it
/// and disposes it when it's disposed, and a caller's <see cref="Dispose()"/> or <see cref="DisposeAsync"/> leaves it
/// running, as disposing an <c>HttpClient</c> from <c>IHttpClientFactory</c> leaves its handler. A client you construct, or
/// build with <see cref="CreateBuilder"/>, is yours to dispose.
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using var zabbix = new ZabbixClient("https://zabbix.example/", token);
///
/// var hosts = await zabbix.Hosts
///     .Where(h =&gt; h.Status == ZabbixHostStatus.Enabled &amp;&amp; h.VisibleName.Contains("web"))
///     .ToListAsync();
///
/// ZabbixHostGroupId groupId = await zabbix.HostGroups.CreateAsync("Linux servers");
/// await zabbix.Hosts.CreateAsync("web-02", [groupId]);
/// double load = await zabbix.Hosts.ByName("web-01").GetLastAsync(ZabbixItemKeys.Cpu.Load());
/// </code>
/// </example>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public partial class ZabbixClient : IDisposable, IAsyncDisposable
{
    // The debugger shows the client by its name, endpoint and the kind of its credential: never the credential itself.
    private string DebuggerDisplay => $"{Name} {(_endpoint is null ? "(no endpoint)" : Community.Zabbix.Diagnostics.ZabbixDiagnosticUri.ForDisplay(_endpoint).ToString())} ({_credential.GetType().Name})";

    private static readonly JsonTypeInfo<JsonElement> s_element = (JsonTypeInfo<JsonElement>)ZabbixJson.Options.GetTypeInfo(typeof(JsonElement));
    // Null only in a client built for mocking, whose members are overridden; Built says so to a member that is not.
    private readonly ZabbixHostCollection? _all;
    private readonly Uri? _endpoint;
    private readonly Uri? _frontendUri;
    private readonly IZabbixTransport? _transport;
    private readonly ZabbixApi? _api;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The container that built the telemetry owns and disposes it.")]
    private readonly Diagnostics.ZabbixTreeTelemetry? _treeTelemetry;
    private readonly CancellationTokenSource _disposed = new();
    private readonly Lock _gate = new();
    private readonly ILogger _logger;
    private readonly ZabbixCredential _credential;
    // The container a constructor or a builder built the client in, which the client disposes; null for a client the
    // application's container holds.
    private ServiceProvider? _container;
    private VersionRead? _apiVersion;
    private bool _disposedFlag;
    private bool _shared;                                                // the container's: a caller's dispose leaves it running
    private bool _released;                                              // the container's owner let it go

    private static ZabbixSessionCredential FromLogin(NetworkCredential login)
    {
        ArgumentNullException.ThrowIfNull(login);
        return ZabbixCredential.FromLogin(login.UserName, login.Password);
    }

    /// <summary>Initializes a client for mocking; every member of a client built this way is to be overridden.</summary>
    protected ZabbixClient()
    {
        _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        _credential = ZabbixCredential.Anonymous;
        Name = Options.DefaultName;
        Time = TimeProvider.System;
        Loggers = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
        ResourceLogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        Stopping = _disposed.Token;
    }

    /// <summary>Initializes a client at <paramref name="endpoint"/> that sends an API token (<em>Users, API tokens</em> in the frontend).</summary>
    /// <param name="endpoint">The frontend's address, e.g. <c>https://zabbix.example/</c>, or the JSON-RPC endpoint; an absolute URL.</param>
    /// <param name="token">The API token to send with every call.</param>
    /// <exception cref="ArgumentException"><paramref name="token"/> is empty, or <paramref name="endpoint"/> is plain <c>http</c> to another host (<see cref="ZabbixClientOptions.AllowUnencryptedCredentials"/>).</exception>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> or <paramref name="token"/> is <see langword="null"/>.</exception>
    /// <exception cref="UriFormatException"><paramref name="endpoint"/> isn't an absolute URL.</exception>
    public ZabbixClient([StringSyntax(StringSyntaxAttribute.Uri)] string endpoint, [ZabbixSecret] string token)
        : this(AbsoluteUri(endpoint), ZabbixCredential.FromApiToken(token))
    {
    }

    /// <summary>Initializes a client at <paramref name="endpoint"/> that sends an API token (<em>Users, API tokens</em> in the frontend).</summary>
    /// <param name="endpoint">The frontend's address, e.g. <c>https://zabbix.example/</c>, or the JSON-RPC endpoint.</param>
    /// <param name="token">The API token to send with every call.</param>
    /// <exception cref="ArgumentException"><paramref name="token"/> is empty, or <paramref name="endpoint"/> isn't an absolute address or is plain <c>http</c> to another host (<see cref="ZabbixClientOptions.AllowUnencryptedCredentials"/>).</exception>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> or <paramref name="token"/> is <see langword="null"/>.</exception>
    public ZabbixClient(Uri endpoint, [ZabbixSecret] string token)
        : this(endpoint, ZabbixCredential.FromApiToken(token))
    {
    }

    /// <summary>Initializes a client at <paramref name="endpoint"/> that logs in with a user's name and password on its first call.</summary>
    /// <param name="endpoint">The frontend's address, e.g. <c>https://zabbix.example/</c>, or the JSON-RPC endpoint; an absolute URL.</param>
    /// <param name="login">The user's name and password; only those two are read.</param>
    /// <exception cref="ArgumentException">The user's name or password is empty, or <paramref name="endpoint"/> is plain <c>http</c> to another host (<see cref="ZabbixClientOptions.AllowUnencryptedCredentials"/>).</exception>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> or <paramref name="login"/> is <see langword="null"/>.</exception>
    /// <exception cref="UriFormatException"><paramref name="endpoint"/> isn't an absolute URL.</exception>
    public ZabbixClient([StringSyntax(StringSyntaxAttribute.Uri)] string endpoint, NetworkCredential login)
        : this(AbsoluteUri(endpoint), FromLogin(login))
    {
    }

    /// <summary>Initializes a client at <paramref name="endpoint"/> that logs in with a user's name and password on its first call.</summary>
    /// <param name="endpoint">The frontend's address, e.g. <c>https://zabbix.example/</c>, or the JSON-RPC endpoint.</param>
    /// <param name="login">The user's name and password; only those two are read.</param>
    /// <exception cref="ArgumentException">The user's name or password is empty, or <paramref name="endpoint"/> isn't an absolute address or is plain <c>http</c> to another host (<see cref="ZabbixClientOptions.AllowUnencryptedCredentials"/>).</exception>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> or <paramref name="login"/> is <see langword="null"/>.</exception>
    public ZabbixClient(Uri endpoint, NetworkCredential login)
        : this(endpoint, FromLogin(login))
    {
    }

    /// <summary>Initializes a client at <paramref name="endpoint"/>, spoken to with <paramref name="credential"/>, such as one that reads a vault.</summary>
    /// <param name="endpoint">The frontend's address, e.g. <c>https://zabbix.example/</c>, or the JSON-RPC endpoint; an absolute URL.</param>
    /// <param name="credential">How requests prove who they are: your own, <see cref="ZabbixCredential.FromApiToken"/>, <see cref="ZabbixCredential.FromLogin"/>, or <see cref="ZabbixCredential.Anonymous"/> for the methods that need no authentication. It stays yours: the client never disposes it.</param>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> is plain <c>http</c> to another host and the credential isn't anonymous (<see cref="ZabbixClientOptions.AllowUnencryptedCredentials"/>).</exception>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> or <paramref name="credential"/> is <see langword="null"/>.</exception>
    /// <exception cref="UriFormatException"><paramref name="endpoint"/> isn't an absolute URL.</exception>
    public ZabbixClient([StringSyntax(StringSyntaxAttribute.Uri)] string endpoint, ZabbixCredential credential)
        : this(AbsoluteUri(endpoint), credential)
    {
    }

    /// <summary>Initializes a client at <paramref name="endpoint"/>, spoken to with <paramref name="credential"/>, such as one that reads a vault.</summary>
    /// <param name="endpoint">The frontend's address, e.g. <c>https://zabbix.example/</c>, or the JSON-RPC endpoint, <c>https://zabbix.example/api_jsonrpc.php</c> (<see cref="ZabbixClientOptions.GetApiEndpoint"/>).</param>
    /// <param name="credential">How requests prove who they are: your own, <see cref="ZabbixCredential.FromApiToken"/>, <see cref="ZabbixCredential.FromLogin"/>, or <see cref="ZabbixCredential.Anonymous"/> for the methods that need no authentication. It stays yours: the client never disposes it.</param>
    /// <remarks>
    /// It's the client <c>ZabbixClient.CreateBuilder().WithEndpoint(endpoint).WithCredential(credential).Build()</c> builds, in a
    /// container of its own that it disposes.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> isn't an absolute address, or is plain <c>http</c> to another host and the credential isn't anonymous (<see cref="ZabbixClientOptions.AllowUnencryptedCredentials"/>).</exception>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> or <paramref name="credential"/> is <see langword="null"/>.</exception>
    public ZabbixClient(Uri endpoint, ZabbixCredential credential)
        : this(ZabbixClientBuilder.Compose(endpoint, credential))
    {
    }

    /// <summary>Initializes a client as <paramref name="options"/> say: its address, its token or login, and its limits and deadlines.</summary>
    /// <param name="options">The client's options, copied: a later change to them doesn't reach the client.</param>
    /// <exception cref="ArgumentException">The options don't validate: there is no <see cref="ZabbixClientOptions.Endpoint"/>, for one. The inner exception holds each failure.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// await using var zabbix = new ZabbixClient(new ZabbixClientOptions
    /// {
    ///     Endpoint = new Uri("https://zabbix.example/"),
    ///     ApiToken = token,
    ///     MaxConnectionsPerServer = 20,
    /// });
    /// </code>
    /// </example>
    public ZabbixClient(ZabbixClientOptions options)
        : this(options, null, null, null)
    {
    }

    /// <summary>Initializes a client as <paramref name="options"/> say, with the application's logging, clock and meters.</summary>
    /// <param name="options">The client's options, copied: a later change to them doesn't reach the client.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock the deadlines, sessions and watchers run on; the system's when <see langword="null"/>.</param>
    /// <param name="meters">The application's meter factory, which the client's metrics are created on; the client's own when <see langword="null"/>. The caller keeps owning it.</param>
    /// <exception cref="ArgumentException">The options don't validate; the inner exception holds each failure.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ZabbixClient(ZabbixClientOptions options, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(ZabbixClientBuilder.Compose(null, null, options, loggers, time, meters))
    {
    }

    /// <summary>Initializes a client at <paramref name="endpoint"/>, spoken to with <paramref name="credential"/>, whose limits and deadlines <paramref name="options"/> say.</summary>
    /// <param name="endpoint">The frontend's address, e.g. <c>https://zabbix.example/</c>, or the JSON-RPC endpoint; an absolute URL. It replaces the options' <see cref="ZabbixClientOptions.Endpoint"/>.</param>
    /// <param name="credential">How requests prove who they are. It stays yours: the client never disposes it. The options may not carry another: no <see cref="ZabbixClientOptions.ApiToken"/>, and no login.</param>
    /// <param name="options">The client's other options, copied: a later change to them doesn't reach the client.</param>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> isn't an absolute address, or the options don't validate with the other two; the inner exception holds each failure.</exception>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public ZabbixClient(Uri endpoint, ZabbixCredential credential, ZabbixClientOptions options)
        : this(ZabbixClientBuilder.Compose(endpoint ?? throw new ArgumentNullException(nameof(endpoint)), credential ?? throw new ArgumentNullException(nameof(credential)), options, null, null, null))
    {
    }

    // The container a constructor composed, which the client owns from here.
    private ZabbixClient(ServiceProvider container)
        : this(Options.DefaultName, container, container)
    {
    }

    /// <summary>The client the registration builds from its container, which owns it.</summary>
    /// <param name="name">The client's name, the key it's registered under.</param>
    /// <param name="services">The container the client was registered in.</param>
    internal ZabbixClient(string name, IServiceProvider services)
        : this(name, services, container: null)
    {
    }

    private ZabbixClient(string name, IServiceProvider services, ServiceProvider? container)
    {
        Name = name;
        try
        {
            ZabbixClientOptions options = services.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get(name);
            _credential = services.GetRequiredKeyedService<ZabbixCredential>(name);
            _transport = services.GetRequiredKeyedService<IZabbixTransport>(name);
            _endpoint = ZabbixHttp.WithoutUserInfo(ZabbixClientOptions.GetApiEndpoint(options.Endpoint ?? throw new OptionsValidationException(name, typeof(ZabbixClientOptions), [ZabbixClientOptions.EndpointRequired])));
            _frontendUri = ZabbixFrontend.BaseOf(_endpoint, options.FrontendUri);
            Time = services.GetRequiredService<TimeProvider>();
            Loggers = services.GetRequiredService<ILoggerFactory>();
            _treeTelemetry = services.GetRequiredService<Diagnostics.ZabbixTreeTelemetry>();
        }
        catch
        {
            container?.Dispose();
            _disposed.Dispose();
            throw;
        }
        _container = container;
        Stopping = _disposed.Token;
        _logger = Loggers.CreateLogger<ZabbixClient>();
        ResourceLogger = Loggers.CreateLogger<ZabbixResource>();
        _api = Wire(new ZabbixApi(_transport, GetApiVersionAsync));
        _all = new ZabbixHostCollection(this, new ZabbixSelection());
    }

    /// <summary>
    /// A client of <paramref name="client"/>'s server, with its name, endpoint and credential, whose calls go through
    /// <paramref name="transport"/>: the client a <see cref="ZabbixBatch"/>'s calls are made on. It's shared, so a caller's
    /// dispose leaves it, and it stops with <paramref name="client"/>.
    /// </summary>
    /// <param name="client">The client whose server, credential and services it shares.</param>
    /// <param name="transport">The transport its calls go through.</param>
    /// <param name="apiVersion">The server's version, as its generated clients ask for it.</param>
    private protected ZabbixClient(ZabbixClient client, IZabbixTransport transport, Func<CancellationToken, Task<Version>> apiVersion)
    {
        ArgumentNullException.ThrowIfNull(client);
        Name = client.Name;
        _credential = client._credential;
        _transport = transport;
        _endpoint = client._endpoint;
        _frontendUri = client._frontendUri;
        _treeTelemetry = client._treeTelemetry;
        Time = client.Time;
        Loggers = client.Loggers;
        Stopping = client.Stopping;
        _logger = client._logger;
        ResourceLogger = client.ResourceLogger;
        _shared = true;
        _api = Wire(new ZabbixApi(transport, apiVersion));
        _all = new ZabbixHostCollection(this, new ZabbixSelection());
    }

    // The clients that reach this client back (a host's resource, a group's, a template's) and the history's clock.
    private ZabbixApi Wire(ZabbixApi api)
    {
        api.Hosts.Owner = this;
        api.Items.Owner = this;
        api.HostGroups.Owner = this;
        api.Templates.Owner = this;
        api.History.Time = Time;
        return api;
    }

    /// <summary>
    /// Starts a batch of calls to send to the server together, as one JSON-RPC batch in one request. No call that carries
    /// the client's credential is sent until its <see cref="ZabbixBatch.SendAsync"/>; each call then has the outcome it would
    /// have had sent on its own. A method sent without a credential (<c>apiinfo.version</c>, <c>user.login</c>,
    /// <c>user.checkAuthentication</c>) is no part of the batch: <see cref="ZabbixBatch.Add{TResult}"/> sends it at once.
    /// </summary>
    /// <returns>An empty batch, which the caller disposes.</returns>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    /// <example>
    /// <code language="csharp">
    /// await using ZabbixBatch batch = zabbix.CreateBatch();
    /// var groups = batch.Add(z =&gt; z.HostGroups.Where(g =&gt; g.Name == "Linux servers").ToListAsync());
    /// var proxies = batch.Add(z =&gt; z.Proxies.Where(p =&gt; p.Name == "edge-01").ToListAsync());
    /// await batch.SendAsync();
    /// </code>
    /// </example>
    public virtual ZabbixBatch CreateBatch()
    {
        ThrowIfDisposed();
        return new ZabbixBatch(this, _transport as JsonRpcTransport);
    }

    /// <summary>The server's API version when this client has read it, without asking; <see langword="null"/> before.</summary>
    internal Version? ReadApiVersion
    {
        get
        {
            lock (_gate) return _apiVersion is { Task.IsCompletedSuccessfully: true } read ? read.Version : null;
        }
    }

    /// <summary>
    /// Starts a builder for a client with more than an address and a credential to set: options, resilience, logging or the
    /// clock.
    /// </summary>
    /// <returns>A builder whose <see cref="ZabbixClientBuilder.Build"/> returns the client.</returns>
    /// <example>
    /// <code language="csharp">
    /// await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
    ///     .WithEndpoint("https://zabbix.example/")
    ///     .WithToken(token)
    ///     .WithTimeout(ZabbixApiMethod.ConfigurationImport, TimeSpan.FromMinutes(5))
    ///     .Build();
    /// </code>
    /// </example>
    public static ZabbixClientBuilder CreateBuilder() => new();

    /// <summary>
    /// Gives the client the container a <see cref="ZabbixClientBuilder"/> built it in, to dispose with itself. The client is
    /// the caller's from then on, not shared.
    /// </summary>
    /// <param name="container">The builder's container, which built this client.</param>
    internal void OwnContainer(ServiceProvider container)
    {
        lock (_gate) _shared = false;
        Volatile.Write(ref _container, container);
    }

    /// <summary>Makes the client the container's, which <see cref="ZabbixClientOwner"/> releases when the container is disposed.</summary>
    /// <returns>This client.</returns>
    internal ZabbixClient Share()
    {
        lock (_gate) _shared = true;
        return this;
    }

    /// <summary>Releases the client, shared or not, at once: the container's synchronous disposal, through <see cref="ZabbixClientOwner"/>.</summary>
    internal void Release()
    {
        lock (_gate) _released = true;
        Dispose();
    }

    /// <summary>Releases the client, shared or not, ending its login session first: the container's disposal, through <see cref="ZabbixClientOwner"/>.</summary>
    /// <returns>A task that completes when the client is released.</returns>
    internal ValueTask ReleaseAsync()
    {
        lock (_gate) _released = true;
        return DisposeAsync();
    }

    /// <summary>Whether a container shares the client: it owns it, and a caller's dispose leaves it running.</summary>
    internal bool IsShared
    {
        get { lock (_gate) return _shared && !_released; }
    }

    /// <summary>The pull plane's telemetry: history pages, watcher ticks.</summary>
    internal Diagnostics.ZabbixTreeTelemetry TreeTelemetry => Built(_treeTelemetry);

    /// <summary>Cancelled when the client is disposed: its watchers stop with it.</summary>
    internal CancellationToken Stopping { get; }

    /// <summary>The clock every watcher on this client polls by.</summary>
    internal TimeProvider Time { get; }

    /// <summary>Where this client's resources log.</summary>
    internal ILoggerFactory Loggers { get; }

    /// <summary>The one logger every resource of this client writes to, made once.</summary>
    internal ILogger ResourceLogger { get; }

    /// <summary>Every host on the server: enumerate it for the hosts, reach one by name, <c>AllHosts.ByName("web-01")</c>, or ask it and every item answers.</summary>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    /// <exception cref="InvalidOperationException">The client was built for mocking, and this member isn't overridden.</exception>
    public virtual ZabbixHostCollection AllHosts
    {
        get
        {
            ThrowIfDisposed();
            return Built(_all);
        }
    }

    // The trapper's port when hanode.get names none: the server's default listen port (zabbix_server.conf, ListenPort).
    private const int DefaultTrapperPort = 10051;

    /// <summary>
    /// The server's trapper, as the API names it: the address and port of the active node (<c>hanode.get</c>, reads), the
    /// frontend's own rule for where to send what it sends to the server (<c>ZBase.php</c>: <c>$ZBX_SERVER</c>, else the
    /// node whose status is active). A node that names no port listens on 10051.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The active node, in the order the server lists them; empty when the API names none with an address.</returns>
    /// <exception cref="ZabbixApiException">The server answered <c>hanode.get</c> with an error.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="JsonException">The result is not what the model reads.</exception>
    /// <remarks>
    /// The API's host is not the trapper's: a frontend often runs apart from the server, so no node is guessed from the
    /// endpoint. Give a sender or a module's connection the trapper where the API names none.
    /// </remarks>
    public virtual async Task<IReadOnlyList<DnsEndPoint>> GetTrapperNodesAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var active = new ZabbixHANodeGetParameters
        {
            Output = [ZabbixHANodeFields.Address, ZabbixHANodeFields.Port, ZabbixHANodeFields.Status],
            Filter = new() { ["status"] = (long)ZabbixHANodeStatus.Active },
        };
        List<DnsEndPoint> nodes = [];
        foreach (ZabbixHANode node in await HANodes.ListAsync(active, cancellationToken).ConfigureAwait(false))
        {
            if (!string.IsNullOrEmpty(node.Address)) nodes.Add(new DnsEndPoint(node.Address, node.Port?.Number ?? DefaultTrapperPort));
        }
        return nodes;
    }

    /// <inheritdoc cref="ZabbixResource.EnumerateLastValuesAsync(CancellationToken)"/>
    public virtual IAsyncEnumerable<ZabbixValue> EnumerateLastValuesAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return Built(_all).EnumerateLastValuesAsync(cancellationToken);
    }

    /// <inheritdoc cref="ZabbixResource.EnumerateHistoryAsync(DateTimeOffset, CancellationToken)"/>
    public IAsyncEnumerable<ZabbixValue> EnumerateHistoryAsync(DateTimeOffset from, CancellationToken cancellationToken = default) => EnumerateHistoryAsync(from, null, cancellationToken);

    /// <inheritdoc cref="ZabbixResource.EnumerateHistoryAsync(DateTimeOffset, DateTimeOffset?, CancellationToken)"/>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
        Justification = "The window is from and to, as the history.get parameters' TimeFrom and TimeTo are; a Visual Basic caller writes [to].")]
    public virtual IAsyncEnumerable<ZabbixValue> EnumerateHistoryAsync(DateTimeOffset from, DateTimeOffset? to, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return Built(_all).EnumerateHistoryAsync(from, to, cancellationToken);
    }

    /// <summary>Observes every item on the server under <paramref name="plan"/>, as <see cref="ZabbixResource.Watch(ZabbixWatchPlan)"/> observes a node's.</summary>
    /// <param name="plan">How often, and how a reader is buffered.</param>
    /// <returns>The running watcher.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="plan"/>'s <see cref="ZabbixWatchPlan.FullMode"/> is <see cref="System.Threading.Channels.BoundedChannelFullMode.Wait"/>: a reader can't hold up the poll.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A time, a limit or the full mode of <paramref name="plan"/> is out of its range.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    /// <exception cref="InvalidOperationException">The client was built for mocking, and this member isn't overridden.</exception>
    public virtual ZabbixWatcher Watch(ZabbixWatchPlan plan)
    {
        ThrowIfDisposed();
        return Built(_all).Watch(plan);
    }

    /// <summary>The name it was registered under; empty for the unnamed client.</summary>
    public virtual string Name { get; }

    /// <summary>Where the server is, without any user info the configured URI carried (never sent, so never kept).</summary>
    /// <exception cref="InvalidOperationException">The client was built for mocking, and this member isn't overridden.</exception>
    public virtual Uri Endpoint => Built(_endpoint);

    /// <summary>
    /// Where the web frontend is: <see cref="ZabbixClientOptions.FrontendUri"/> when set, else the folder of
    /// <see cref="Endpoint"/> (<c>https://zabbix.example/api_jsonrpc.php</c> gives <c>https://zabbix.example/</c>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The client was built for mocking, and this member isn't overridden.</exception>
    public virtual Uri FrontendUri => Built(_frontendUri);

    /// <summary>
    /// The web frontend of this server: <see cref="FrontendUri"/> with the server's version
    /// (<see cref="GetApiVersionAsync"/>, read once and kept), whose <see cref="ZabbixFrontend.UriFor(IZabbixFrontendPage)"/> gives the page
    /// of any object: <c>(await client.GetFrontendAsync()).UriFor(host)</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the version read, when it is not yet known.</param>
    /// <returns>The frontend.</returns>
    /// <exception cref="ZabbixVersionException">The server runs a version older than 7.0.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public virtual async Task<ZabbixFrontend> GetFrontendAsync(CancellationToken cancellationToken = default)
        => new(FrontendUri, await GetApiVersionAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>The request/reply transport the clients and <see cref="SendAsync(ZabbixApiMethod, JsonElement, CancellationToken)"/> share.</summary>
    internal IZabbixTransport Transport => Built(_transport);

    /// <summary>
    /// The clients the generated properties (<see cref="Hosts"/>, <see cref="Items"/>, …) hand out: each property throws
    /// <see cref="ObjectDisposedException"/> once the client is disposed, through this check, before anything is sent.
    /// </summary>
    internal ZabbixApi Api
    {
        get
        {
            ThrowIfDisposed();
            return Built(_api);
        }
    }

    /// <summary>Calls <paramref name="method"/> and reads its <c>result</c> as <typeparamref name="TResult"/>.</summary>
    /// <typeparam name="TParameters">The parameters' type.</typeparam>
    /// <typeparam name="TResult">The result's type.</typeparam>
    /// <param name="method">The API method: <see cref="ZabbixApiMethod.HostGet"/>, or <c>new ZabbixApiMethod("object.method")</c>.</param>
    /// <param name="parameters">The method's parameters, written as the request's <c>params</c>.</param>
    /// <param name="parametersInfo">The type information the parameters are serialized with.</param>
    /// <param name="resultInfo">The type information the <c>result</c> is read with.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The call's <c>result</c>, read as <typeparamref name="TResult"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ZabbixApiException">The API answered with an error object.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="JsonException">The result is not what the model reads.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public virtual Task<TResult> SendAsync<TParameters, TResult>(
        ZabbixApiMethod method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, JsonTypeInfo<TResult> resultInfo, CancellationToken cancellationToken = default)
    {
        ZabbixApiMethod.ThrowIfDefault(method);
        ThrowIfDisposed();
        return Transport.SendAsync(method.Name, parameters, parametersInfo, resultInfo, cancellationToken);
    }

    /// <summary>Calls <paramref name="method"/> and returns its raw <c>result</c>.</summary>
    /// <typeparam name="TParameters">The parameters' type.</typeparam>
    /// <param name="method">The API method: <see cref="ZabbixApiMethod.HostGet"/>, or <c>new ZabbixApiMethod("object.method")</c>.</param>
    /// <param name="parameters">The method's parameters, written as the request's <c>params</c>.</param>
    /// <param name="parametersInfo">The type information the parameters are serialized with.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The call's <c>result</c>, as the server answered it.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ZabbixApiException">The API answered with an error object.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public virtual Task<JsonElement> SendAsync<TParameters>(
        ZabbixApiMethod method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, CancellationToken cancellationToken = default)
    {
        ZabbixApiMethod.ThrowIfDefault(method);
        ThrowIfDisposed();
        return Transport.SendAsync(method.Name, parameters, parametersInfo, cancellationToken);
    }

    /// <summary>
    /// Calls <paramref name="method"/> with <paramref name="parameters"/> as its <c>params</c> and returns its raw
    /// <c>result</c>: the raw door for a method the clients do not name, without a type of its own. Build the parameters with
    /// <see cref="JsonSerializer.SerializeToElement{TValue}(TValue, JsonTypeInfo{TValue})"/>, or pass their text to
    /// <see cref="SendAsync(ZabbixApiMethod, string, CancellationToken)"/>, which needs no document.
    /// </summary>
    /// <param name="method">The API method: <see cref="ZabbixApiMethod.HostGet"/>, or <c>new ZabbixApiMethod("object.method")</c>.</param>
    /// <param name="parameters">The method's parameters, as JSON.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The call's <c>result</c>, as the server answered it.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ZabbixApiException">The API answered with an error object.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public virtual Task<JsonElement> SendAsync(ZabbixApiMethod method, JsonElement parameters, CancellationToken cancellationToken = default)
    {
        ZabbixApiMethod.ThrowIfDefault(method);
        ThrowIfDisposed();
        return Transport.SendAsync(method.Name, parameters, s_element, cancellationToken);
    }

    /// <summary>
    /// Calls <paramref name="method"/> with the JSON text <paramref name="parameters"/> as its <c>params</c> and returns its
    /// raw <c>result</c>: the raw door's text form. The text is checked to be one JSON value and written as it is, with no
    /// document parsed and left to dispose; the result owns its memory, so it outlives the call.
    /// </summary>
    /// <param name="method">The API method: <see cref="ZabbixApiMethod.HostGet"/>, or <c>new ZabbixApiMethod("object.method")</c>.</param>
    /// <param name="parameters">The method's parameters, as JSON text: <c>{"output":["hostid"]}</c>.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The call's <c>result</c>, as the server answered it.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value, or <paramref name="parameters"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="parameters"/> is <see langword="null"/>.</exception>
    /// <exception cref="JsonException"><paramref name="parameters"/> is not one JSON value; nothing was sent.</exception>
    /// <exception cref="ZabbixApiException">The API answered with an error object.</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    /// <example>
    /// <code language="csharp">
    /// JsonElement hosts = await zabbix.SendAsync(ZabbixApiMethod.HostGet, """{"output":["hostid","host"]}""");
    /// </code>
    /// </example>
    public virtual Task<JsonElement> SendAsync(ZabbixApiMethod method, [StringSyntax(StringSyntaxAttribute.Json)] string parameters, CancellationToken cancellationToken = default)
    {
        ZabbixApiMethod.ThrowIfDefault(method);
        ArgumentException.ThrowIfNullOrEmpty(parameters);
        ThrowIfDisposed();
        return Transport.SendAsync(method.Name, new ZabbixRawJson(parameters), ZabbixRawJson.TypeInfo, cancellationToken);
    }

    /// <summary>
    /// Ends the login session this client's <see cref="ZabbixSessionCredential"/> holds (<c>user.logout</c>), so the next
    /// request logs in again. Nothing is sent when the credential holds no session (an API token, anonymous, or no login
    /// yet). <see cref="DisposeAsync"/> calls it too, as a best effort; call it to see the request and its failure.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>A task that completes when the session was ended.</returns>
    /// <exception cref="ZabbixApiException">The server refused the logout.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public virtual Task LogOffAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _credential is ZabbixSessionCredential login && login.SessionOf(Transport) is { } session ? EndSessionAsync(login, session, cancellationToken) : Task.CompletedTask;
    }

    // Past the disposal check: DisposeAsync marks the client disposed before it logs the session out.
    // A session the server says is over already (expired, or ended elsewhere) is forgotten all the same, so the next request
    // logs in again rather than send it, and the refusal still reaches the caller (DisposeAsync logs it). The transport
    // never renews a session for user.logout: it would log in only to end the new session.
    private async Task EndSessionAsync(ZabbixSessionCredential login, [ZabbixSecret] string session, CancellationToken cancellationToken)
    {
        try
        {
            await Built(_api).Users.LogOffAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ZabbixApiException ended) when (ended.Kind is ZabbixApiErrorKind.SessionTerminated or ZabbixApiErrorKind.NotAuthorized)
        {
            login.Forget(session);
            throw;
        }
        login.Forget(session);
        ApiLog.LoggedOut(_logger, Name);
    }

    /// <summary>
    /// The server's API version (<c>apiinfo.version</c>, sent without an <c>Authorization</c> header), read once and kept:
    /// the frontend's version, always a plain <c>X.Y.Z</c> (<c>8.0.0</c> on 8.0.0rc1). A failed read is not kept, so the
    /// next call asks again. The generated clients gate the methods and members not in every version on it (a call to one
    /// the version does not have throws <see cref="ZabbixVersionException"/> before anything is sent; a method the server
    /// no longer has, <c>host.massupdate</c> on 8.0, is emulated with the methods it has), and the tree asks 8.0 for uncut
    /// binary and JSON history.
    /// </summary>
    /// <param name="cancellationToken">
    /// Cancels this caller's wait. The read is shared by every caller waiting on it: it is cancelled at the server (the
    /// request aborted) when the last of them stops waiting, or when this client is disposed, and a cancelled read is not
    /// kept.
    /// </param>
    /// <returns>The version.</returns>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public virtual Task<Version> GetApiVersionAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return WaitForApiVersionAsync(cancellationToken);
    }

    private async Task<Version> WaitForApiVersionAsync(CancellationToken cancellationToken)
    {
        VersionRead read;
        bool started = false;
        lock (_gate)
        {
            if (_apiVersion is null || _apiVersion.Task.IsFaulted || _apiVersion.Task.IsCanceled)
            {
                _apiVersion = new VersionRead(Stopping);
                started = true;
            }
            read = _apiVersion;
            read.Waiters++;
        }
        // Only the read's task is published under the lock. Its request starts here, outside it: the request's synchronous
        // start runs unknown code (activity listeners, logger providers, a caller's handlers), which must not hold up
        // IsShared, Dispose or any other version waiter, as the session credential starts its login.
        if (started) read.Start(ReadApiVersionAsync);
        try
        {
            return await read.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            bool abandon;
            lock (_gate)
            {
                // The last waiter leaving an unfinished read aborts it; otherwise a cancelled wait (Ctrl+C on
                // Connect-ZbxServer) would leave the request running until the pipeline's deadline. An abandoned read is forgotten here, so
                // no later caller joins it; a finished one is released by whoever leaves it last.
                abandon = --read.Waiters == 0 && !read.Task.IsCompleted;
                if (abandon && ReferenceEquals(_apiVersion, read)) _apiVersion = null;
            }
            if (abandon) await read.AbandonAsync().ConfigureAwait(false);
            else if (read.Task.IsCompleted) read.Dispose();
        }
    }

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposedFlag), this);

    private async Task<Version> ReadApiVersionAsync(CancellationToken cancellationToken)
    {
        Version version = await ApiInfo.GetVersionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            Uri address = Community.Zabbix.Diagnostics.ZabbixDiagnosticUri.ForDisplay(Endpoint);
            ApiLog.ApiVersion(_logger, Name, address, version);
        }
        return version;
    }

    /// <summary>
    /// One shared <c>apiinfo.version</c> read and its abort: cancelled by the client's disposal (linked) or by its last
    /// waiter; <see cref="Waiters"/> is guarded by the client's gate. Nobody cancels a read once it finished or was
    /// abandoned, so disposing its source then (idempotent) never races a cancellation.
    /// </summary>
    private sealed class VersionRead : IDisposable
    {
        private readonly CancellationTokenSource _abort;
        // Taken while the source is new: a client disposed before the read starts has cancelled and released it.
        private readonly CancellationToken _aborted;
        private readonly TaskCompletionSource<Version> _version = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public VersionRead(CancellationToken stopping)
        {
            _abort = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            _aborted = _abort.Token;
        }

        /// <summary>The read's outcome, published before it starts.</summary>
        public Task<Version> Task => _version.Task;

        /// <summary>The version, once <see cref="Task"/> succeeded.</summary>
        public Version? Version { get; private set; }

        /// <summary>Starts the read, once, by the waiter that published it; its every outcome reaches <see cref="Task"/>.</summary>
        /// <param name="read">The <c>apiinfo.version</c> call.</param>
        public void Start(Func<CancellationToken, Task<Version>> read) => _ = CompleteAsync(read(_aborted));

        private async Task CompleteAsync(Task<Version> attempt)
        {
            await ((Task)attempt).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (attempt.IsCompletedSuccessfully) Version = await attempt.ConfigureAwait(false);     // ended: it returns at once
            _version.TrySetFromTask(attempt);
        }

        public int Waiters { get; set; }

        // Returns once the aborted request has ended, so no resilience execution is still pending when the caller goes
        // on (the standard handler's registry, disposed with a request in flight, polls for it every second
        // of the container's clock for up to 30 s, Polly's ExecutionTrackingComponent; on a clock that does not move,
        // for ever). The abort is prompt; the wait is for the request's unwinding, not for the server.
        public async Task AbandonAsync()
        {
            // A disposed client already cancelled it through the link (and released it).
            if (!_abort.IsCancellationRequested) await _abort.CancelAsync().ConfigureAwait(false);
            await ((Task)Task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            _abort.Dispose();
        }

        public void Dispose() => _abort.Dispose();
    }

    /// <summary>
    /// Stops this client's watchers (their readers end) and, for a client its constructor or a <see cref="ZabbixClientBuilder"/>
    /// built, releases the container it was built in. A shared client, one a container handed out, is left running: the
    /// container disposes it. Safe to call more than once, from any thread. A login session
    /// (<see cref="ZabbixSessionCredential"/>) is not ended, because ending it is a request: the server expires it after its
    /// idle time. <see cref="DisposeAsync"/> and <see cref="LogOffAsync"/> end it.
    /// </summary>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the client holds; see <see cref="Dispose()"/>. A shared client is released only by its container.</summary>
    /// <param name="disposing">Whether this is <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing || IsShared || Interlocked.Exchange(ref _disposedFlag, true)) return;
        _disposed.Cancel();
        _disposed.Dispose();
        lock (_gate) _apiVersion?.Dispose();                                         // cancelled through the link above
        // The container a builder built the client in disposes the client too; that call returns at once.
        Interlocked.Exchange(ref _container, null)?.Dispose();
    }

    /// <summary>
    /// Ends a login session the client's <see cref="ZabbixSessionCredential"/> holds (<c>user.logout</c>, best effort: a
    /// failure is logged at Debug and the session is left to expire), then stops this client's watchers and, for a client its
    /// constructor or a <see cref="ZabbixClientBuilder"/> built, releases the container it was built in. A shared client, one
    /// a container handed out, is left running: the container disposes it. Safe to call more than once, from any thread; it
    /// never throws.
    /// </summary>
    /// <returns>When released.</returns>
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Ends the login session and releases what the client holds; see <see cref="DisposeAsync"/>. A shared client is
    /// released only by its container.
    /// </summary>
    /// <returns>When released.</returns>
    protected virtual ValueTask DisposeAsyncCore() => ReleaseHeldAsync();

    private async ValueTask ReleaseHeldAsync()
    {
        if (IsShared || Interlocked.Exchange(ref _disposedFlag, true)) return;
        if (_credential is ZabbixSessionCredential login && login.SessionOf(Transport) is { } session) await LogOutQuietlyAsync(login, session).ConfigureAwait(false);
        await _disposed.CancelAsync().ConfigureAwait(false);
        _disposed.Dispose();
        lock (_gate) _apiVersion?.Dispose();                                         // cancelled through the link above
        if (Interlocked.Exchange(ref _container, null) is { } container) await container.DisposeAsync().ConfigureAwait(false);
    }

    // Best effort by contract: a disposal that throws would leave the container unreleased, and a session that could not
    // be ended expires on the server's side. The request is bounded by the transport's own deadlines.
    private async Task LogOutQuietlyAsync(ZabbixSessionCredential login, [ZabbixSecret] string session)
    {
        try
        {
            await EndSessionAsync(login, session, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)    // whatever the request did, the disposal goes on
        {
            login.Forget(session);
            string errorType = Diagnostics.ZabbixErrorType.Of(failure);
            ApiLog.LogoutFailed(_logger, Name, errorType, failure);
        }
    }

    private static T Built<T>(T? value) where T : class
        => value ?? throw new InvalidOperationException("The client was built for mocking, and this member is not overridden.");

    // The string overloads' URL: absolute, as the frontend's address or the endpoint must be.
    private static Uri AbsoluteUri(string endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return new Uri(endpoint, UriKind.Absolute);
    }
}
