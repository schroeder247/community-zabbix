// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;
using Microsoft.Extensions.Configuration;
using ZabbixItemCallback = System.Func<Community.Zabbix.ZabbixItemKey, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<Community.Zabbix.ZabbixAgentAnswer>>;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Represents an active or passive agent kept running as a session in the runspace. It is
/// started by <c>Start-ZbxActiveAgent</c>/<c>Start-ZbxPassiveAgent</c>, found by <c>Get-ZbxActiveAgent</c>/
/// <c>Get-ZbxPassiveAgent</c>, stopped by <c>Stop-ZbxActiveAgent</c>/<c>Stop-ZbxPassiveAgent</c> — or when the
/// runspace closes. It builds the SDK's <see cref="ZabbixActiveAgent"/> or <see cref="ZabbixPassiveAgent"/> with its builder,
/// as an application does (<see cref="ZabbixSessionHost"/>), on the module's logging, bridged to this session's own
/// <see cref="ZabbixPowerShellLoggerProvider"/> (flushed by every command that touches the session, as
/// <see cref="ZabbixConnection"/> flushes its own). A scriptblock goes into the agent's <c>Items</c>, so one registered
/// after the start is answered from the next check on.
/// </summary>
public sealed class ZabbixAgentSession : IZabbixSessionKind<ZabbixAgentSession>, IZabbixLoggedSession
{
    private readonly ZabbixSessionHost _host;
    private readonly ZabbixItemDictionary _handlers;
    // Each key a scriptblock is registered for, with the answer it replaced at its first registration: a built-in,
    // bundled or plugin answer to give back when the scriptblock is unregistered, or null where nothing answered the key.
    private readonly Dictionary<string, ZabbixItemCallback?> _replaced = new(StringComparer.Ordinal);
    private readonly Lock _registrationGate = new();
    private readonly Lock _bridgeGate = new();
    private ZabbixScriptRunspace? _bridge;
    private bool _stopped;

    // The four every Zabbix agent answers, which the agent adds, with the bundled items, as it starts.
    private static readonly FrozenSet<string> s_builtInKeys = FrozenSet.Create(StringComparer.Ordinal, "agent.ping", "agent.version", "agent.hostname", "system.uname");

    // The keys the agent's plugins put in its table, which the table held before the agent started.
    private readonly FrozenSet<string> _pluginKeys;

    private ZabbixAgentSession(string name, ZabbixAgentKind kind, string hostName, DateTimeOffset started, ZabbixSessionHost host, IReadOnlyList<ZabbixComponentStatus> statuses, ZabbixListener? listener,
        ZabbixItemDictionary handlers, FrozenSet<string> pluginKeys)
    {
        _pluginKeys = pluginKeys;
        Name = name;
        Kind = kind;
        HostName = hostName;
        Started = started;
        _host = host;
        AgentStatus = statuses.Count > 0 ? statuses[0] : null;
        DestinationStatus = statuses;
        Listener = listener;
        _handlers = handlers;
    }

    /// <summary>
    /// The keys this session answers: the built-in keys plus every scriptblock registered on it through
    /// <see cref="RegisterHandler(string, ZabbixHandlerScript, IReadOnlyList{object})"/> (<c>Register-ZbxAgentHandler</c>). The same instance the host reads live on every check, so a registration takes effect on the
    /// session's very next dispatch.
    /// </summary>
    internal ZabbixItemDictionary Handlers => _handlers;

    /// <summary>
    /// The keys the session's host gets items for (<c>Initialize-</c>, <c>Publish-</c>, <c>Get-ZbxAgentHost</c>): the four
    /// every Zabbix agent answers, its plugins' keys and every key a scriptblock is registered for; never the bundled items,
    /// Zabbix's own keys, which take parameters the session cannot guess and whose items Zabbix's templates bring.
    /// </summary>
    internal IReadOnlyList<string> ProvisionedKeys
    {
        get
        {
            lock (_registrationGate) return [.. _handlers.Keys.Where(key => s_builtInKeys.Contains(key) || _pluginKeys.Contains(key) || _replaced.ContainsKey(key))];
        }
    }

    /// <summary>What <c>agent.hostname</c> answers, and (for an active agent) the host the server assigns items to — the same value <c>Initialize-ZbxAgentHost</c> defaults <c>-HostName</c> to.</summary>
    internal string HostName { get; }

    /// <summary>
    /// What <c>Initialize-</c>/<c>Publish-ZbxAgentHost</c> provisioned on the server for this session — the host,
    /// its interface and its items — or <see langword="null"/> before either has run. Kept here, per session, never
    /// static: <c>Get-</c>/<c>Unpublish-ZbxAgentHost</c> read it to know
    /// exactly what belongs to this session and nothing else. A plain mutable property, not a constructor
    /// dependency: the bookkeeping is optional and starts empty for a session nobody has published yet.
    /// </summary>
    internal ZabbixAgentHostRecord? HostRecord { get; set; }

    /// <summary>
    /// Registers <paramref name="script"/> under <paramref name="keyName"/> on this session's own dedicated
    /// <see cref="ZabbixScriptRunspace"/> (built lazily, on the first registration) — never on the caller's pipeline
    /// thread and never on the session's own loop thread, either of which the scriptblock is unsafe to run on. The answer
    /// the key had before its first scriptblock is kept for <see cref="UnregisterHandler(string)"/> to give back.
    /// </summary>
    internal void RegisterHandler(string keyName, ZabbixHandlerScript script, IReadOnlyList<object?> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyName);
        // Refused before anything is touched: a name the table would refuse must leave no bookkeeping behind (the key would
        // read as registered, and Unregister- would "remove" a handler that never was) and open no runspace.
        if (!ZabbixAgentKeyNameAttribute.IsKeyName(keyName))
            throw new ArgumentException($"'{keyName}' is not an item key name: a name has no parameters (app.queue.depth, not app.queue.depth[orders]).", nameof(keyName));
        ZabbixItemCallback handler = ScriptHandler(script, arguments);
        lock (_registrationGate)
        {
            // The table first: it is the one that can refuse, and what it replaced is recorded only once it has taken the handler.
            ZabbixItemCallback? earlier = _handlers.TryGetValue(keyName, out ZabbixItemCallback? held) ? held : null;
            _handlers[keyName] = handler;
            _replaced.TryAdd(keyName, earlier);
        }
    }

    // A -Handler binding the start put in the table: the answer it replaced is the one the key had before the binding.
    private void RegisterStarting(ZabbixAgentHandlerBinding binding, ZabbixItemCallback? replaced)
    {
        ZabbixItemCallback handler = ScriptHandler(binding.Script ?? throw new InvalidOperationException("the binding's script was not captured by the command that started the session"), binding.ArgumentList);
        lock (_registrationGate)
        {
            _replaced.TryAdd(binding.KeyName, replaced);
            _handlers[binding.KeyName] = handler;
        }
    }

    // What answers a key with a scriptblock, run on the session's own runspace.
    private ZabbixItemCallback ScriptHandler(ZabbixHandlerScript script, IReadOnlyList<object?> arguments)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(arguments);
        ZabbixScriptRunspace bridge = Bridge();
        ZabbixItemCallback handler = async (key, cancellationToken) =>
        {
            try
            {
                PSDataCollection<PSObject> output = await bridge.InvokeAsync(script, [key, .. arguments], cancellationToken).ConfigureAwait(false);
                // Everything the scriptblock wrote is the value, each object on a line of its own, as a UserParameter's
                // whole output is: never the last object alone, with the rest dropped in silence.
                string?[] lines = [.. output.Where(written => written is not null).Select(written => LanguagePrimitives.ConvertTo<string>(written.BaseObject))];
                return new ZabbixAgentAnswer(key, lines.Length == 0 ? null : string.Join('\n', lines), null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                // ZabbixScriptRunspace.Invoke already recorded the handler span/duration/outcome and logged the
                // failure (Zabbix.PowerShell.Diagnostics.ZabbixPowerShellLog.HandlerInvocationFailed); this call site
                // only turns it into the answer the SDK's check dispatch expects.
                return new ZabbixAgentAnswer(key, null, failure.Message);
            }
        };
        return handler;
    }

    /// <summary>Whether a scriptblock is registered for <paramref name="keyName"/> (<see cref="RegisterHandler(string, ZabbixHandlerScript, IReadOnlyList{object})"/>).</summary>
    /// <param name="keyName">The key's name.</param>
    /// <returns><see langword="true"/> when one is; a built-in, bundled or plugin answer alone is not.</returns>
    internal bool HasRegisteredHandler(string keyName)
    {
        lock (_registrationGate) return _replaced.ContainsKey(keyName);
    }

    /// <summary>
    /// Removes the scriptblock registered for <paramref name="keyName"/> and gives back the answer it replaced, a built-in,
    /// bundled or plugin answer of the same name, or none; the session answers from that on its next check.
    /// </summary>
    /// <param name="keyName">The key's name.</param>
    /// <returns><see langword="true"/> when a scriptblock was registered for the key; otherwise <see langword="false"/>, and nothing changes.</returns>
    internal bool UnregisterHandler(string keyName)
    {
        lock (_registrationGate)
        {
            if (!_replaced.Remove(keyName, out ZabbixItemCallback? replaced)) return false;
            if (replaced is null) _handlers.Remove(keyName);
            else _handlers[keyName] = replaced;
            return true;
        }
    }

    private ZabbixScriptRunspace Bridge()
    {
        lock (_bridgeGate)
        {
            return _bridge ??= new ZabbixScriptRunspace(telemetry: _host.Telemetry, handlerKind: "agent-item", sessionContext: _host.SessionContext, module: ZabbixScriptRunspace.Manifest(typeof(ZabbixAgentSession), "Community.Zabbix.Agent"),
                log: _host.Loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.AgentHandler"));
        }
    }

    /// <summary>The running agent session of <paramref name="kind"/> named <paramref name="name"/> in <paramref name="context"/>, or <see langword="null"/>.</summary>
    /// <param name="context">The runspace's context.</param>
    /// <param name="name">The name.</param>
    /// <param name="kind">The agent.</param>
    internal static ZabbixAgentSession? Find(ZabbixContext context, string name, ZabbixAgentKind kind)
        => context.Sessions.TryGet(name, out ZabbixAgentSession? session) && session.Kind == kind ? session : null;

    /// <summary>The agent's word in a message: <c>active</c> or <c>passive</c>.</summary>
    /// <param name="kind">The agent.</param>
    internal static string Word(ZabbixAgentKind kind) => kind == ZabbixAgentKind.Passive ? "passive" : "active";

    /// <inheritdoc/>
    public string Name { get; }

    /// <summary>The session's name, so the object binds where a name goes and reads as its name in a string.</summary>
    /// <returns><see cref="Name"/>.</returns>
    public override string ToString() => Name;

    /// <inheritdoc/>
    static string IZabbixSessionKind<ZabbixAgentSession>.Kind => "agent";

    // The two kinds share this type: a command named for one kind (Stop-ZbxPassiveAgent) is offered that kind's
    // sessions, a command for either (Register-ZbxAgentHandler) both.
    static bool IZabbixSessionKind<ZabbixAgentSession>.Offers(ZabbixAgentSession session, string commandName)
        => commandName.Contains("PassiveAgent", StringComparison.OrdinalIgnoreCase) ? session.Kind == ZabbixAgentKind.Passive
            : !commandName.Contains("ActiveAgent", StringComparison.OrdinalIgnoreCase) || session.Kind == ZabbixAgentKind.Active;

    /// <summary>The agent the session runs: active or passive.</summary>
    public ZabbixAgentKind Kind { get; }

    /// <inheritdoc/>
    public DateTimeOffset Started { get; }

    /// <summary>What an active agent's send loop is doing (deliveries, drops, faults) for its first destination; <see langword="null"/> for a passive agent.</summary>
    public ZabbixComponentStatus? AgentStatus { get; }

    /// <summary>
    /// What an active agent's send loop is doing for each of its destinations, in <c>-Server</c> order: one per
    /// <c>,</c>-separated destination, each with its own connection and delivery accounting; empty for a passive agent.
    /// </summary>
    public IReadOnlyList<ZabbixComponentStatus> DestinationStatus { get; }

    /// <summary>A passive agent's listener (its local endpoint, connections in flight); <see langword="null"/> for an active agent.</summary>
    public ZabbixListener? Listener { get; }

    /// <summary>The bridge from this session's own loggers (its background loops run off any command's pipeline) to whichever command next flushes it.</summary>
    internal ZabbixPowerShellLoggerProvider Logs => _host.Logs;

    /// <inheritdoc/>
    ZabbixPowerShellLoggerProvider IZabbixLoggedSession.Logs => Logs;

    /// <summary>An active agent: the SDK's class, built by its builder, one destination per <c>ServerActive</c> element over the session's one table.</summary>
    internal static async Task<ZabbixAgentSession> StartActiveAsync(string name, Action<ZabbixActiveAgentOptions> configure, ZabbixBufferMode bufferMode, string? bufferPath, ZabbixPluginOptions? plugins, IConfiguration? pluginSettings,
        IReadOnlyList<ZabbixAgentHandlerBinding> handlers, TimeProvider time, CancellationToken cancellationToken)
    {
        var starting = new StartingTable(handlers);
        ZabbixActiveAgent? agent = null;
        ZabbixSessionHost host = await ZabbixSessionHost.StartAsync("ActiveAgent", name, time, (loggers, meters) =>
        {
            ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder(name)
                .Configure(configure)
                .UseLogging(loggers)
                .UseTimeProvider(time)
                .UseMeterFactory(meters);
            // The command makes -BufferPath mandatory beside a mode that keeps values on disk.
            switch (bufferMode)
            {
                case ZabbixBufferMode.Disk:
                    builder.UseFileStore(bufferPath!);
                    break;
                case ZabbixBufferMode.Hybrid:
                    builder.UseHybridStore(bufferPath!);
                    break;
            }
            if (plugins is not null && pluginSettings is not null) builder.AddPlugins(plugins, pluginSettings);
            else if (plugins is not null) builder.AddPlugins(plugins);
            agent = builder.Build();
            starting.Fill(agent.Items);
            return new ZabbixSessionComponent(agent.StartAsync, agent.StopAsync, agent.DisposeAsync);
        }, cancellationToken).ConfigureAwait(false);
        ZabbixActiveAgent started = agent ?? throw new System.Diagnostics.UnreachableException("The session builds its agent before it returns.");
        return await starting.AttachAsync(new ZabbixAgentSession(name, ZabbixAgentKind.Active, started.Options.HostName, time.GetUtcNow(), host, started.Statuses, listener: null, started.Items, starting.PluginKeys))
            .ConfigureAwait(false);
    }

    /// <summary>A passive agent: the SDK's class, built by its builder, its listener on the SDK's socket transport.</summary>
    internal static async Task<ZabbixAgentSession> StartPassiveAsync(string name, Action<ZabbixPassiveAgentOptions> configure, ZabbixPluginOptions? plugins, IConfiguration? pluginSettings,
        IReadOnlyList<ZabbixAgentHandlerBinding> handlers, TimeProvider time, CancellationToken cancellationToken)
    {
        var starting = new StartingTable(handlers);
        ZabbixPassiveAgent? agent = null;
        ZabbixSessionHost host = await ZabbixSessionHost.StartAsync("PassiveAgent", name, time, (loggers, meters) =>
        {
            ZabbixPassiveAgentBuilder builder = ZabbixPassiveAgent.CreateBuilder(name)
                .Configure(configure)
                .UseLogging(loggers)
                .UseTimeProvider(time)
                .UseMeterFactory(meters);
            if (plugins is not null && pluginSettings is not null) builder.AddPlugins(plugins, pluginSettings);
            else if (plugins is not null) builder.AddPlugins(plugins);
            agent = builder.Build();
            starting.Fill(agent.Items);
            return new ZabbixSessionComponent(agent.StartAsync, agent.StopAsync, agent.DisposeAsync);
        }, cancellationToken).ConfigureAwait(false);
        ZabbixPassiveAgent started = agent ?? throw new System.Diagnostics.UnreachableException("The session builds its agent before it returns.");
        return await starting.AttachAsync(new ZabbixAgentSession(name, ZabbixAgentKind.Passive, started.Options.HostName, time.GetUtcNow(), host, statuses: [], started.Listener, started.Items, starting.PluginKeys))
            .ConfigureAwait(false);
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
            await _host.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            if (_bridge is not null) await _bridge.DisposeAsync().ConfigureAwait(false);
        }
    }

    // The agent's table between its build and its start: what its plugins put there (the agent adds its defaults, the four
    // and the bundled items, as it starts), and the -Handler bindings, which answer from the first check. A binding's key
    // waits for the session, which the start returns, and then answers as the session does.
    private sealed class StartingTable
    {
        private readonly IReadOnlyList<ZabbixAgentHandlerBinding> _bindings;
        private readonly TaskCompletionSource<ZabbixAgentSession> _session = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Dictionary<string, ZabbixItemCallback?> _replaced = new(StringComparer.Ordinal);
        // Each binding's key with the answer that waits for the session, in a table of their own first: it refuses a key
        // that isn't a name here, before any agent is built.
        private readonly ZabbixItemDictionary _waiting = new();

        public StartingTable(IReadOnlyList<ZabbixAgentHandlerBinding> bindings)
        {
            _bindings = bindings;
            foreach (ZabbixAgentHandlerBinding binding in bindings)
            {
                string keyName = binding.KeyName;
                _waiting[keyName] = async (key, cancellationToken) =>
                {
                    ZabbixAgentSession session = await _session.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                    return session._handlers.TryGetValue(keyName, out ZabbixItemCallback? answer)
                        ? await answer(key, cancellationToken).ConfigureAwait(false)
                        : new ZabbixAgentAnswer(key, null, $"No handler answers '{keyName}' any more.");
                };
            }
        }

        public FrozenSet<string> PluginKeys { get; private set; } = FrozenSet<string>.Empty;

        public void Fill(ZabbixItemDictionary items)
        {
            PluginKeys = items.Keys.ToFrozenSet(StringComparer.Ordinal);
            foreach ((string keyName, ZabbixItemCallback waiting) in _waiting)
            {
                _replaced[keyName] = items.TryGetValue(keyName, out ZabbixItemCallback? earlier) ? earlier : null;
                items[keyName] = waiting;
            }
        }

        // A session that cannot take its bindings (its script runspace does not open) is stopped: no command could reach
        // it, since the start that fails gives it no name in the runspace.
        public async Task<ZabbixAgentSession> AttachAsync(ZabbixAgentSession session)
        {
            try
            {
                foreach (ZabbixAgentHandlerBinding binding in _bindings) session.RegisterStarting(binding, _replaced[binding.KeyName]);
            }
            catch
            {
                await ((IAsyncDisposable)session).DisposeAsync().ConfigureAwait(false);
                throw;
            }
            _session.SetResult(session);
            return session;
        }
    }
}
