// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Collections;
using System.Management.Automation;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;
using Community.Zabbix.Proxy;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Represents a passive proxy's listener kept running as a session: the server comes to it. Built as an application on the
/// SDK builds one, with <see cref="ZabbixPassiveProxy.CreateBuilder"/> on the session's logging and meters
/// (<see cref="ZabbixSessionHost"/>). The proxy's <c>OnConfiguration</c>, <c>OnStatistics</c>, <c>OnQueue</c> and <c>AddProvider</c> answer
/// with what the <c>Register-ZbxPassiveProxy*</c> commands register while the session runs.
/// </summary>
public sealed class ZabbixPassiveProxySession : IZabbixSessionKind<ZabbixPassiveProxySession>, IZabbixLoggedSession
{
    private readonly ZabbixSessionHost _session;
    private readonly ZabbixPassiveProxy _host;
    private readonly Registered _registered;
    private readonly Lock _bridgeGate = new();
    private ZabbixScriptRunspace? _bridge;
    private ZabbixScriptRunspace? _taskBridge;                                              // the task handler's own: a long command holds no pull
    private bool _stopped;

    private ZabbixPassiveProxySession(string name, DateTimeOffset started, ZabbixSessionHost session, ZabbixPassiveProxy host, Registered registered)
    {
        Name = name;
        Started = started;
        _session = session;
        _host = host;
        _registered = registered;
    }

    private ZabbixScriptRunspace Bridge()
    {
        lock (_bridgeGate)
        {
            return _bridge ??= NewRunspace();
        }
    }

    // The task handler runs on a runspace of its own: a runspace runs one scriptblock at a time, and a remote command that
    // runs for minutes would otherwise hold every provider and handler, and so every answer to the server, for as long.
    private ZabbixScriptRunspace TaskBridge()
    {
        lock (_bridgeGate)
        {
            return _taskBridge ??= NewRunspace();
        }
    }

    private ZabbixScriptRunspace NewRunspace()
        => new(telemetry: _session.Telemetry, handlerKind: "passive-proxy", sessionContext: _session.SessionContext, module: ZabbixScriptRunspace.Manifest(typeof(ZabbixPassiveProxySession), "Community.Zabbix.Proxy"),
            log: HandlerLog());

    private ILogger HandlerLog() => _session.Loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.PassiveProxyHandler");

    /// <summary>
    /// Registers <paramref name="script"/> as what answers this session's proxy's <c>OnConfiguration</c>: invoked with the
    /// incoming and held <see cref="ZabbixProxyConfiguration"/>, then <paramref name="arguments"/>. It vetoes the
    /// configuration by writing a string that isn't blank (the reason), <see langword="false"/> or a refusing
    /// <see cref="ZabbixProxyConfigurationVerdict"/>, or by throwing; nothing, <see langword="null"/>, <see langword="true"/>
    /// or an accepting verdict accepts it. Any other object it writes (a number a method call leaked) is no answer: it is
    /// an error in the session's log and the configuration is accepted. A later registration replaces it.
    /// </summary>
    internal void RegisterConfigHandler(ZabbixHandlerScript script, IReadOnlyList<object?> arguments)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(arguments);
        ZabbixScriptRunspace bridge = Bridge();
        ILogger log = HandlerLog();
        _registered.Config = async (incoming, held, cancellationToken) =>
        {
            try
            {
                PSDataCollection<PSObject> output = await bridge.InvokeAsync(script, [incoming, held, .. arguments], cancellationToken).ConfigureAwait(false);
                ZabbixProxyConfigurationVerdict verdict = Verdict(output, out IReadOnlyList<string> refused);
                if (refused.Count > 0)
                {
                    ZabbixPowerShellLog.HandlerOutputRefused(log, "passive-proxy", "the configuration handler wrote " + string.Join(", ", refused)
                        + ": it vetoes with a string (the reason) or $false, and accepts with nothing or $true; other output is no answer");
                }
                return verdict;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return ZabbixProxyConfigurationVerdict.Refuse(string.IsNullOrWhiteSpace(failure.Message) ? failure.GetType().Name : failure.Message);
            }
        };
    }

    /// <summary>The reason a configuration is refused with when its handler answers <see langword="false"/>.</summary>
    internal const string RefusedByHandler = "the configuration handler refused it";

    // The handler's verdict from everything it wrote: the first veto wins, and what is no answer is named for the log.
    internal static ZabbixProxyConfigurationVerdict Verdict(IEnumerable<PSObject?> output, out IReadOnlyList<string> refused)
    {
        ZabbixProxyConfigurationVerdict? veto = null;
        List<string> unknown = [];
        foreach (PSObject? written in output)
        {
            switch (written?.BaseObject)
            {
                case null or true:
                    break;
                case string reason:
                    if (!string.IsNullOrWhiteSpace(reason)) veto ??= ZabbixProxyConfigurationVerdict.Refuse(reason);
                    break;
                case false:
                    veto ??= ZabbixProxyConfigurationVerdict.Refuse(RefusedByHandler);
                    break;
                case ZabbixProxyConfigurationVerdict given:
                    if (!given.IsAccepted) veto ??= given;
                    break;
                case { } other:
                    string type = other.GetType().FullName ?? other.GetType().Name;
                    if (!unknown.Contains(type)) unknown.Add(type);
                    break;
            }
        }
        refused = unknown;
        return veto ?? ZabbixProxyConfigurationVerdict.Accepted;
    }

    /// <summary>Takes the configuration handler away, so every configuration is accepted again; <see langword="false"/> when none is registered.</summary>
    internal bool UnregisterConfigHandler()
    {
        bool had = _registered.Config is not null;
        _registered.Config = null;
        return had;
    }

    /// <summary>
    /// Registers <paramref name="script"/> under <paramref name="providerName"/> as one of the providers this session's
    /// proxy asks before each pull, in place of the provider already under that name: invoked with the held
    /// <see cref="ZabbixProxyConfiguration"/>, then <paramref name="arguments"/>; what it writes is one page
    /// (<see cref="ZabbixProxyScripts.ToPage"/>).
    /// </summary>
    internal void RegisterDataProvider(string providerName, ZabbixHandlerScript script, IReadOnlyList<object?> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(arguments);
        _registered.Scripts.SetProvider(providerName, ZabbixProxyScripts.DataProvider(Bridge(), script, arguments, HandlerLog(), "passive-proxy"));
    }

    /// <summary>Takes the data provider under <paramref name="providerName"/> away; <see langword="false"/> when there is none.</summary>
    internal bool UnregisterDataProvider(string providerName) => _registered.Scripts.RemoveProvider(providerName);

    /// <summary>
    /// Registers <paramref name="script"/> as the handler for a task the server sends with its <c>proxy tasks</c> and
    /// <c>proxy data</c> requests, on a runspace of its own (<see cref="ZabbixProxyScripts.TaskHandler"/>). A later
    /// registration replaces it.
    /// </summary>
    internal void RegisterTaskHandler(ZabbixHandlerScript script, IReadOnlyList<object?> arguments)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(arguments);
        _registered.Scripts.TaskHandler = ZabbixProxyScripts.TaskHandler(TaskBridge(), script, arguments, _session.Loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.PassiveProxy"), "PassiveProxy", Name);
    }

    /// <summary>Takes the task handler away; <see langword="false"/> when none is registered.</summary>
    internal bool UnregisterTaskHandler()
    {
        bool had = _registered.Scripts.TaskHandler is not null;
        _registered.Scripts.TaskHandler = null;
        return had;
    }

    /// <summary>
    /// Registers <paramref name="script"/> as what answers this session's proxy's <c>OnStatistics</c> and <c>OnQueue</c>:
    /// invoked with the <c>zabbix.stats</c> request (<see cref="ZabbixProxyStatisticsRequest"/>: its type, and the queue's
    /// window), then <paramref name="arguments"/>. For the internal statistics its last output is a
    /// <see cref="ZabbixServerStatistics"/>, or an <see cref="IDictionary"/> (typically a hashtable) of the reply's <c>data</c>
    /// keys, each value as the module's untyped JSON crosses the edge (<see cref="ZabbixJsonShape.FromValue"/>: a date as Unix
    /// seconds), read as the wire client reads a proxy's statistics (<see cref="ZabbixWireJson"/>); for the queue, the count, a
    /// number. An answer of another shape for the request's type is an error in the session's log and the request is
    /// answered as with no provider. A later registration replaces it.
    /// </summary>
    internal void RegisterStatsProvider(ZabbixHandlerScript script, IReadOnlyList<object?> arguments)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(arguments);
        ZabbixScriptRunspace bridge = Bridge();
        _registered.Log = HandlerLog();
        _registered.Stats = async (request, cancellationToken) =>
        {
            PSDataCollection<PSObject> output = await bridge.InvokeAsync(script, [request, .. arguments], cancellationToken).ConfigureAwait(false);
            return output.Count > 0 ? output[^1]?.BaseObject : null;
        };
    }

    /// <summary>Takes the statistics provider away; <see langword="false"/> when none is registered.</summary>
    internal bool UnregisterStatsProvider()
    {
        bool had = _registered.Stats is not null;
        _registered.Stats = null;
        return had;
    }

    /// <summary>The names of the registered data providers, in the order they are asked before each pull.</summary>
    public IReadOnlyList<string> DataProviders => _registered.Scripts.ProviderNames;

    /// <summary>Whether a task handler is registered (<c>Register-ZbxPassiveProxyTaskHandler</c>); without one the server's tasks fail.</summary>
    public bool HasTaskHandler => _registered.Scripts.TaskHandler is not null;

    /// <summary>Whether a configuration handler is registered (<c>Register-ZbxPassiveProxyConfigHandler</c>); without one every configuration is accepted.</summary>
    public bool HasConfigHandler => _registered.Config is not null;

    /// <summary>Whether a statistics provider is registered (<c>Register-ZbxPassiveProxyStatsProvider</c>).</summary>
    public bool HasStatsProvider => _registered.Stats is not null;

    /// <inheritdoc/>
    public string Name { get; }

    /// <summary>The session's name, so the object binds where a name goes and reads as its name in a string.</summary>
    /// <returns><see cref="Name"/>.</returns>
    public override string ToString() => Name;

    /// <inheritdoc/>
    static string IZabbixSessionKind<ZabbixPassiveProxySession>.Kind => "passive-proxy";

    /// <inheritdoc/>
    public DateTimeOffset Started { get; }

    /// <summary>The listener (its local endpoint, connections in flight).</summary>
    public ZabbixListener? Listener => _host.Listener;

    /// <summary>The configuration held now (merged from the server's <c>proxy config</c> pushes).</summary>
    public ZabbixProxyConfiguration Configuration => _host.Configuration;

    /// <summary>What the store takes: a value of an enabled item of a monitored host in the configuration held now.</summary>
    internal ZabbixProxyAdmission Admission => _host.Admission;

    /// <summary>The store the server's <c>proxy data</c> pulls page from; where <c>Write-ZbxPassiveProxyHistory</c> writes.</summary>
    internal ZabbixStore<ZabbixValue>? Store => _host.Store;

    internal ZabbixPowerShellLoggerProvider Logs => _session.Logs;

    /// <inheritdoc/>
    ZabbixPowerShellLoggerProvider IZabbixLoggedSession.Logs => _session.Logs;

    internal static async Task<ZabbixPassiveProxySession> StartAsync(string name, Action<ZabbixProxyOptions> configure, ZabbixBufferMode bufferMode, string? bufferPath, TimeProvider time, CancellationToken cancellationToken)
    {
        var registered = new Registered(name);
        ZabbixPassiveProxy? proxy = null;
        ZabbixSessionHost session = await ZabbixSessionHost.StartAsync("PassiveProxy", name, time, (loggers, meters) =>
        {
            ILogger log = loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.PassiveProxy");
            proxy = ZabbixPassiveProxy.CreateBuilder(name)
                .Configure(configure)
                .UseBuffer(bufferMode, bufferPath)
                .OnConfiguration(registered.ConfigAsync)
                .OnStatistics(registered.StatsAsync)
                .OnQueue(registered.QueueAsync)
                .OnTask(registered.Scripts.TaskAsync)
                .AddProvider((config, cancellation) => registered.Scripts.ProvideAsync(config, failure => ZabbixPowerShellLog.SessionTickFailed(log, "PassiveProxy", name, failure), cancellation))
                .UseLogging(loggers)
                .UseTimeProvider(time)
                .UseMeterFactory(meters)
                .Build();
            return new ZabbixSessionComponent(proxy.StartAsync, proxy.StopAsync, proxy.DisposeAsync);
        }, cancellationToken).ConfigureAwait(false);
        return new ZabbixPassiveProxySession(name, time.GetUtcNow(), session, proxy ?? throw new System.Diagnostics.UnreachableException("The session builds its proxy before it returns."), registered);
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

    // What the Register-ZbxPassiveProxy* commands register while the session runs. The proxy is built once, with handlers
    // that answer from here, so a scriptblock registered after the start answers the next request.
    private sealed class Registered(string session)
    {
        private ZabbixPassiveProxyConfigurationCallback? _config;
        private ILogger? _log;

        // The data providers and the task handler, as an active proxy's session keeps them.
        public ZabbixProxyRegistrations Scripts { get; } = new("passive-proxy", session, "Register-ZbxPassiveProxyTaskHandler");

        // Where an answer of the wrong shape is said.
        public ILogger? Log
        {
            get => Volatile.Read(ref _log);
            set => Volatile.Write(ref _log, value);
        }

        private Func<ZabbixProxyStatisticsRequest, CancellationToken, Task<object?>>? _stats;

        public ZabbixPassiveProxyConfigurationCallback? Config
        {
            get => Volatile.Read(ref _config);
            set => Volatile.Write(ref _config, value);
        }

        public Func<ZabbixProxyStatisticsRequest, CancellationToken, Task<object?>>? Stats
        {
            get => Volatile.Read(ref _stats);
            set => Volatile.Write(ref _stats, value);
        }

        // Nothing registered accepts the configuration, as a proxy without OnConfiguration does.
        public ValueTask<ZabbixProxyConfigurationVerdict> ConfigAsync(ZabbixProxyConfiguration incoming, ZabbixProxyConfiguration held, CancellationToken cancellationToken)
            => Config is { } config ? config(incoming, held, cancellationToken) : ValueTask.FromResult(ZabbixProxyConfigurationVerdict.Accepted);

        // Nothing registered answers an empty data object, as a proxy without OnStatistics does.
        public async ValueTask<ZabbixServerStatistics?> StatsAsync(ZabbixProxyStatisticsRequest request, CancellationToken cancellationToken)
        {
            if (Stats is not { } stats || await stats(request, cancellationToken).ConfigureAwait(false) is not { } answer) return null;
            if (Statistics(answer) is { } statistics) return statistics;
            Refuse(answer, "the internal statistics are answered with a ZabbixServerStatistics or a hashtable of the reply's data keys");
            return null;
        }

        // Nothing registered answers an empty data object, as a proxy without OnQueue does.
        public async ValueTask<long?> QueueAsync(ZabbixProxyStatisticsRequest request, CancellationToken cancellationToken)
        {
            if (Stats is not { } stats || await stats(request, cancellationToken).ConfigureAwait(false) is not { } answer) return null;
            if (answer is not (IDictionary or ZabbixServerStatistics) && LanguagePrimitives.TryConvertTo(answer, System.Globalization.CultureInfo.InvariantCulture, out long count)) return count;
            Refuse(answer, "the queue request is answered with the count, a number");
            return null;
        }

        private void Refuse(object answer, string expected)
        {
            if (Log is { } log) ZabbixPowerShellLog.HandlerOutputRefused(log, "passive-proxy", $"the statistics provider wrote {answer.GetType().FullName}: {expected}");
        }

        // The scriptblock's statistics: the record itself, or a dictionary of the reply's data keys, read as the wire client
        // reads a proxy's statistics, so a key the record doesn't model is kept as an additional field.
        private static ZabbixServerStatistics? Statistics(object? output)
        {
            if (output is ZabbixServerStatistics statistics) return statistics;
            if (output is not IDictionary map) return null;
            var json = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(json))
            {
                writer.WriteStartObject();
                foreach (DictionaryEntry entry in map)
                {
                    writer.WritePropertyName(entry.Key.ToString() ?? string.Empty);
                    ZabbixJsonShape.FromValue(entry.Value).WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            return JsonSerializer.Deserialize(json.WrittenSpan, (JsonTypeInfo<ZabbixServerStatistics>)ZabbixWireJson.Options.GetTypeInfo(typeof(ZabbixServerStatistics)));
        }
    }
}
