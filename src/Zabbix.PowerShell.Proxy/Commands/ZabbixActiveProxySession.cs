// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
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
    private readonly Registered _registered;
    private readonly Lock _bridgeGate = new();
    private ZabbixScriptRunspace? _bridge;
    private ZabbixScriptRunspace? _taskBridge;                                              // the task handler's own: a long command holds no provider
    private bool _stopped;

    private ZabbixActiveProxySession(string name, DateTimeOffset started, ZabbixSessionHost session, ZabbixActiveProxy host, Registered registered)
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

    /// <summary>
    /// Registers <paramref name="scriptBlock"/> as one more of the providers the proxy asks before each upload, on this
    /// session's own runspace: invoked with the configuration held, then <paramref name="arguments"/>, its last output a
    /// <see cref="ZabbixProxyDataPage"/> (<see langword="null"/> or no output contributes nothing this turn).
    /// </summary>
    internal void RegisterDataProvider(ScriptBlock scriptBlock, IReadOnlyList<object?> arguments)
    {
        ArgumentNullException.ThrowIfNull(scriptBlock);
        ArgumentNullException.ThrowIfNull(arguments);
        ZabbixScriptRunspace bridge = Bridge();
        string scriptText = scriptBlock.ToString();
        _registered.AddProvider(async (config, cancellationToken) =>
        {
            PSDataCollection<PSObject> output = await bridge.InvokeAsync(scriptText, [config, .. arguments], cancellationToken).ConfigureAwait(false);
            PSObject? last = output.Count > 0 ? output[^1] : null;
            return last?.BaseObject as ZabbixProxyDataPage;
        });
    }

    /// <summary>
    /// Registers <paramref name="scriptBlock"/> as the handler for a task the server hands back in an upload's
    /// acknowledgement, on a runspace of its own (the providers' is another, so a long command holds no upload): invoked
    /// with the task, then <paramref name="arguments"/>; for a remote
    /// command its last output becomes the result's <c>info</c> text (success unless the scriptblock throws, in which case
    /// the failure's message is the result and its status is failure). A task with no result in Zabbix's protocol, such as
    /// check-now, runs the scriptblock and reports nothing; its failure is logged. A later registration replaces it.
    /// </summary>
    internal void RegisterTaskHandler(ScriptBlock scriptBlock, IReadOnlyList<object?> arguments)
    {
        ArgumentNullException.ThrowIfNull(scriptBlock);
        ArgumentNullException.ThrowIfNull(arguments);
        ZabbixScriptRunspace bridge = TaskBridge();
        string scriptText = scriptBlock.ToString();
        ILogger log = _session.Loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.ActiveProxy");
        _registered.Handler = async (task, cancellationToken) =>
        {
            // Only a remote command has a result in Zabbix's protocol; a check-now task has none (tm_process_check_now).
            bool command = task.Type == ZabbixProxyTaskType.RemoteCommand;
            try
            {
                PSDataCollection<PSObject> output = await bridge.InvokeAsync(scriptText, [task, .. arguments], cancellationToken).ConfigureAwait(false);
                if (!command) return null;
                PSObject? last = output.Count > 0 ? output[^1] : null;
                string? info = last is null ? null : LanguagePrimitives.ConvertTo<string>(last.BaseObject);
                return new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, ZabbixProxyTaskResultStatus.Completed, info, task.ParentTaskId ?? 0UL);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                if (command) return new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, ZabbixProxyTaskResultStatus.Failed, failure.Message, task.ParentTaskId ?? 0UL);
                ZabbixPowerShellLog.SessionTickFailed(log, "ActiveProxy", Name, failure);
                return null;
            }
        };
    }

    internal static async Task<ZabbixActiveProxySession> StartAsync(string name, string proxyName, IReadOnlyList<DnsEndPoint> nodes, TimeSpan refreshInterval, ZabbixConnectionOptions connection,
        bool waitForServer, TimeProvider time, CancellationToken cancellationToken)
    {
        var registered = new Registered(name);
        ZabbixActiveProxy? proxy = null;
        ZabbixSessionHost session = await ZabbixSessionHost.StartAsync("ActiveProxy", name, time, (loggers, meters) =>
        {
            ILogger log = loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.ActiveProxy");
            ZabbixActiveProxyBuilder builder = ZabbixActiveProxy.CreateBuilder(proxyName);
            foreach (DnsEndPoint node in nodes) builder.WithServer(node);
            proxy = builder
                .Configure(options =>
                {
                    options.UseTrapper = false;
                    options.ConfigurationInterval = refreshInterval;
                    options.Connection = connection;
                    options.WaitForServerAtStart = waitForServer;                       // the command's wait, bounded by its token
                })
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

    // What the Register-ZbxActiveProxy* commands register while the session runs. The proxy is built once, with a provider
    // and a task handler that answer from here, so a scriptblock registered after the start answers the next upload.
    private sealed class Registered(string session)
    {
        private readonly Lock _gate = new();
        private readonly List<ZabbixProxyDataCallback> _providers = [];
        private ZabbixProxyTaskCallback? _handler;

        public ZabbixProxyTaskCallback? Handler
        {
            get => Volatile.Read(ref _handler);
            set => Volatile.Write(ref _handler, value);
        }

        public void AddProvider(ZabbixProxyDataCallback provider)
        {
            lock (_gate) _providers.Add(provider);
        }

        // With no handler registered, a task fails as upstream's does on a proxy that runs no remote commands: the proxy logs
        // it (7018) and reports a remote command back as failed, so the server isn't left waiting for its result.
        public ValueTask<ZabbixProxyTaskResult?> TaskAsync(ZabbixProxyTask task, CancellationToken cancellationToken)
            => Handler is { } handler ? handler(task, cancellationToken)
                : throw new InvalidOperationException($"No task handler is registered on active-proxy session '{session}': Register-ZbxActiveProxyTaskHandler runs the server's tasks.");

        // Every registered scriptblock's page, merged as the proxy merges its providers' pages; one that throws is logged and
        // skipped, so it doesn't cost the others theirs.
        public async ValueTask<ZabbixProxyDataPage?> ProvideAsync(ZabbixProxyConfiguration config, Action<Exception> onFailed, CancellationToken cancellationToken)
        {
            IReadOnlyList<ZabbixProxyDataCallback> providers;
            lock (_gate) providers = [.. _providers];
            if (providers.Count == 0) return null;
            IReadOnlyList<ZabbixProxyDataPage> pages = await ZabbixProxyDataProviders.AskAsync(providers, config, onFailed, cancellationToken).ConfigureAwait(false);
            return pages.Count == 0 ? null : ZabbixProxyDataProviders.Merge(ZabbixProxyDataPage.Empty, pages);
        }
    }
}
