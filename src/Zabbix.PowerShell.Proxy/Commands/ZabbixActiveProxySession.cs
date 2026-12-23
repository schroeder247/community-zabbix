// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;
using Community.Zabbix.Proxy;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Represents an active proxy kept running as a session: the SDK's <see cref="ZabbixActiveProxy"/>, built as an application
/// builds one, with <see cref="ZabbixActiveProxy.CreateBuilder"/> on the session's logging and meters
/// (<see cref="ZabbixSessionHost"/>), and without a trapper (<see cref="ZabbixProxyOptions.UseTrapper"/>). It pulls the
/// configuration every <see cref="RefreshInterval"/> and uploads, on the proxy's own cadence, what the data providers
/// registered with <c>Register-ZbxActiveProxyDataProvider</c> return. Both retry on the SDK's <c>Config</c> and
/// <c>Upload</c> pipelines, a server that disables uploads holds them, and the server's tasks run through
/// <c>Register-ZbxActiveProxyTaskHandler</c>, their results uploaded until the server takes them. Each scriptblock runs on
/// the session's own runspace. <c>Send-ZbxProxyData</c> pushes explicitly, on its own connection.
/// </summary>
public sealed class ZabbixActiveProxySession : IZabbixSessionKind<ZabbixActiveProxySession>, IZabbixLoggedSession
{
    private readonly ZabbixSessionHost _session;
    private readonly ZabbixActiveProxy _host;
    private readonly ZabbixProxyRegistrations _registered;
    private readonly Lock _bridgeGate = new();
    private ZabbixScriptRunspace? _bridge;
    private ZabbixScriptRunspace? _taskBridge;                                              // the task handler's own: a long command holds no provider
    private bool _stopped;

    private ZabbixActiveProxySession(string name, DateTimeOffset started, ZabbixSessionHost session, ZabbixActiveProxy host, ZabbixProxyRegistrations registered)
    {
        Name = name;
        Started = started;
        _session = session;
        _host = host;
        _registered = registered;
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <summary>The session's name, so the object binds where a name goes and reads as its name in a string.</summary>
    /// <returns><see cref="Name"/>.</returns>
    public override string ToString() => Name;

    /// <inheritdoc/>
    static string IZabbixSessionKind<ZabbixActiveProxySession>.Kind => "active-proxy";

    /// <inheritdoc/>
    public DateTimeOffset Started { get; }

    /// <summary>The proxy's name as the server knows it.</summary>
    public string ProxyName => _host.Name;

    /// <summary>The session the server de-duplicates history on.</summary>
    public string Session => _host.Session;

    /// <summary>The protocol version the proxy announces: the one it started with, or the server's, adopted from a refusal that named it.</summary>
    public Version Version => _host.Admission.Protocol;

    /// <summary>The configuration held now: revision 0 until the server has answered a pull.</summary>
    public ZabbixProxyConfiguration Configuration => _host.Configuration;

    /// <summary>Whether the server has disabled uploads and the proxy is holding them, asking with an empty page until it enables them.</summary>
    public bool IsHeld => _host.IsHeld;

    /// <summary>What the proxy is doing: what the server took and refused, and its faults.</summary>
    public ZabbixComponentStatus Status => _host.Status;

    /// <summary>How often the session pulls the configuration, right now.</summary>
    public TimeSpan RefreshInterval => _host.Options.ConfigurationInterval;

    /// <summary>What the store takes: a value of an enabled item of a monitored host in the configuration held now.</summary>
    internal ZabbixProxyAdmission Admission => _host.Admission;

    /// <summary>The store the uploads page from; where <c>Write-ZbxActiveProxyHistory</c> writes.</summary>
    internal ZabbixStore<ZabbixValue>? Store => _host.Store;

    internal ZabbixPowerShellLoggerProvider Logs => _session.Logs;

    /// <summary>The SDK's proxy the session hosts.</summary>
    internal ZabbixActiveProxy Proxy => _host;

    /// <inheritdoc/>
    ZabbixPowerShellLoggerProvider IZabbixLoggedSession.Logs => _session.Logs;

    /// <summary>
    /// Changes how often the running session pulls the configuration, without stopping it: the proxy reads its
    /// <see cref="ZabbixProxyOptions.ConfigurationInterval"/> again after each pull, so the new interval applies from the next.
    /// </summary>
    /// <param name="interval">The new refresh interval.</param>
    internal void Retune(TimeSpan interval)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _stopped), this);
        _host.Options.ConfigurationInterval = interval;
    }

    private ZabbixScriptRunspace Bridge()
    {
        lock (_bridgeGate)
        {
            return _bridge ??= NewRunspace();
        }
    }

    // The task handler runs on a runspace of its own: a runspace runs one scriptblock at a time, and a remote command that
    // runs for minutes would otherwise hold every provider, and so every upload, for as long.
    private ZabbixScriptRunspace TaskBridge()
    {
        lock (_bridgeGate)
        {
            return _taskBridge ??= NewRunspace();
        }
    }

    private ZabbixScriptRunspace NewRunspace()
        => new(telemetry: _session.Telemetry, handlerKind: "active-proxy", sessionContext: _session.SessionContext, module: ZabbixScriptRunspace.Manifest(typeof(ZabbixActiveProxySession), "Community.Zabbix.Proxy"),
            log: _session.Loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.ActiveProxyHandler"));

    /// <summary>The names of the registered data providers, in the order they are asked before each upload.</summary>
    public IReadOnlyList<string> DataProviders => _registered.ProviderNames;

    /// <summary>Whether a task handler is registered (<c>Register-ZbxActiveProxyTaskHandler</c>); without one the server's tasks fail.</summary>
    public bool HasTaskHandler => _registered.TaskHandler is not null;

    /// <summary>
    /// Registers <paramref name="script"/> under <paramref name="providerName"/> as one of the providers the proxy asks
    /// before each upload, on this session's own runspace, in place of the provider already under that name: invoked with
    /// the configuration held, then <paramref name="arguments"/>; what it writes is one page
    /// (<see cref="ZabbixProxyScripts.ToPage"/>).
    /// </summary>
    internal void RegisterDataProvider(string providerName, ZabbixHandlerScript script, IReadOnlyList<object?> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(arguments);
        _registered.SetProvider(providerName, ZabbixProxyScripts.DataProvider(Bridge(), script, arguments, HandlerLog(), "active-proxy"));
    }

    /// <summary>Takes the data provider under <paramref name="providerName"/> away; <see langword="false"/> when there is none.</summary>
    internal bool UnregisterDataProvider(string providerName) => _registered.RemoveProvider(providerName);

    /// <summary>
    /// Registers <paramref name="script"/> as the handler for a task the server hands back in an upload's
    /// acknowledgement, on a runspace of its own (the providers' is another, so a long command holds no upload)
    /// (<see cref="ZabbixProxyScripts.TaskHandler"/>). A later registration replaces it.
    /// </summary>
    internal void RegisterTaskHandler(ZabbixHandlerScript script, IReadOnlyList<object?> arguments)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(arguments);
        _registered.TaskHandler = ZabbixProxyScripts.TaskHandler(TaskBridge(), script, arguments, _session.Loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.ActiveProxy"), "ActiveProxy", Name);
    }

    /// <summary>Takes the task handler away; <see langword="false"/> when none is registered.</summary>
    internal bool UnregisterTaskHandler()
    {
        bool had = _registered.TaskHandler is not null;
        _registered.TaskHandler = null;
        return had;
    }

    private ILogger HandlerLog() => _session.Loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.ActiveProxyHandler");

    internal static async Task<ZabbixActiveProxySession> StartAsync(string name, string proxyName, IReadOnlyList<DnsEndPoint> nodes, Action<ZabbixProxyOptions> configure,
        ZabbixBufferMode bufferMode, string? bufferPath, TimeProvider time, CancellationToken cancellationToken)
    {
        var registered = new ZabbixProxyRegistrations("active-proxy", name, "Register-ZbxActiveProxyTaskHandler");
        ZabbixActiveProxy? proxy = null;
        ZabbixSessionHost session = await ZabbixSessionHost.StartAsync("ActiveProxy", name, time, (loggers, meters) =>
        {
            ILogger log = loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.ActiveProxy");
            ZabbixActiveProxyBuilder builder = ZabbixActiveProxy.CreateBuilder(proxyName);
            foreach (DnsEndPoint node in nodes) builder.WithServer(node);
            proxy = builder
                .Configure(configure)
                .Configure(options => options.UseTrapper = false)
                .UseBuffer(bufferMode, bufferPath)
                .AddProvider((config, cancellation) => registered.ProvideAsync(config, failure => ZabbixPowerShellLog.SessionTickFailed(log, "ActiveProxy", name, failure), cancellation))
                .OnTask(registered.TaskAsync)
                .UseLogging(loggers)
                .UseTimeProvider(time)
                .UseMeterFactory(meters)
                .Build();
            return new ZabbixSessionComponent(proxy.StartAsync, proxy.StopAsync, proxy.DisposeAsync);
        }, cancellationToken).ConfigureAwait(false);
        return new ZabbixActiveProxySession(name, time.GetUtcNow(), session, proxy ?? throw new System.Diagnostics.UnreachableException("The session builds its proxy before it returns."), registered);
    }

    /// <summary>
    /// Stops the session. Implemented explicitly: the session is the runspace's, stopped by its <c>Stop-</c> command, so a
    /// script holding it has no <c>DisposeAsync()</c> that would leave it listed after it stopped.
    /// </summary>
    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        if (Interlocked.Exchange(ref _stopped, true)) return;
        try
        {
            await _session.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            if (_bridge is not null) await _bridge.DisposeAsync().ConfigureAwait(false);
            if (_taskBridge is not null) await _taskBridge.DisposeAsync().ConfigureAwait(false);
        }
    }
}
