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
            return _bridge ??= new ZabbixScriptRunspace(telemetry: _session.Telemetry, handlerKind: "passive-proxy", sessionContext: _session.SessionContext, module: ZabbixScriptRunspace.Manifest(typeof(ZabbixPassiveProxySession), "Community.Zabbix.Proxy"),
                log: _session.Loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.PassiveProxyHandler"));
        }
    }

    /// <summary>
    /// Registers <paramref name="scriptBlock"/> as what answers this session's proxy's <c>OnConfiguration</c>: invoked with the
    /// incoming and held <see cref="ZabbixProxyConfiguration"/>, then <paramref name="arguments"/>; a non-empty string result
    /// (or a thrown error) vetoes the configuration, anything else accepts it. A later registration replaces it.
    /// </summary>
    internal void RegisterConfigHandler(ScriptBlock scriptBlock, IReadOnlyList<object?> arguments)
    {
        ArgumentNullException.ThrowIfNull(scriptBlock);
        ArgumentNullException.ThrowIfNull(arguments);
        ZabbixScriptRunspace bridge = Bridge();
        string scriptText = scriptBlock.ToString();
        _registered.Config = async (incoming, held, cancellationToken) =>
        {
            try
            {
                PSDataCollection<PSObject> output = await bridge.InvokeAsync(scriptText, [incoming, held, .. arguments], cancellationToken).ConfigureAwait(false);
                PSObject? last = output.Count > 0 ? output[^1] : null;
                string? veto = last is null ? null : LanguagePrimitives.ConvertTo<string>(last.BaseObject);
                return string.IsNullOrWhiteSpace(veto) ? ZabbixProxyConfigurationVerdict.Accepted : ZabbixProxyConfigurationVerdict.Refuse(veto);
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

    /// <summary>
    /// Registers <paramref name="scriptBlock"/> as one more of the providers this session's proxy asks before each pull:
    /// invoked with the held <see cref="ZabbixProxyConfiguration"/>, then <paramref name="arguments"/>, its last output converted
    /// to a <see cref="ZabbixProxyDataPage"/> (<see langword="null"/> or no output contributes nothing this turn).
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
    /// Registers <paramref name="scriptBlock"/> as what answers this session's proxy's <c>OnStatistics</c> and <c>OnQueue</c>:
    /// invoked with the <c>zabbix.stats</c> request (<see cref="ZabbixProxyStatisticsRequest"/>: its type, and the queue's
    /// window), then <paramref name="arguments"/>. For the internal statistics its last output is a
    /// <see cref="ZabbixServerStatistics"/>, or an <see cref="IDictionary"/> (typically a hashtable) of the reply's <c>data</c>
    /// keys, each value as the module's untyped JSON crosses the edge (<see cref="ZabbixJsonShape.FromValue"/>: a date as Unix
    /// seconds), read as the wire client reads a proxy's statistics (<see cref="ZabbixWireJson"/>); for the queue, the count, a
    /// number. A later registration replaces it.
    /// </summary>
    internal void RegisterStatsProvider(ScriptBlock scriptBlock, IReadOnlyList<object?> arguments)
    {
        ArgumentNullException.ThrowIfNull(scriptBlock);
        ArgumentNullException.ThrowIfNull(arguments);
        ZabbixScriptRunspace bridge = Bridge();
        string scriptText = scriptBlock.ToString();
        _registered.Stats = async (request, cancellationToken) =>
        {
            PSDataCollection<PSObject> output = await bridge.InvokeAsync(scriptText, [request, .. arguments], cancellationToken).ConfigureAwait(false);
            return output.Count > 0 ? output[^1]?.BaseObject : null;
        };
    }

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

    internal static async Task<ZabbixPassiveProxySession> StartAsync(string name, Action<ZabbixProxyOptions> configure, TimeProvider time, CancellationToken cancellationToken)
    {
        var registered = new Registered();
        ZabbixPassiveProxy? proxy = null;
        ZabbixSessionHost session = await ZabbixSessionHost.StartAsync("PassiveProxy", name, time, (loggers, meters) =>
        {
            ILogger log = loggers.CreateLogger("Community.Zabbix.PowerShell.Sessions.PassiveProxy");
            proxy = ZabbixPassiveProxy.CreateBuilder(name)
                .Configure(configure)
                .OnConfiguration(registered.ConfigAsync)
                .OnStatistics(registered.StatsAsync)
                .OnQueue(registered.QueueAsync)
                .AddProvider((config, cancellation) => registered.ProvideAsync(config, failure => ZabbixPowerShellLog.SessionTickFailed(log, "PassiveProxy", name, failure), cancellation))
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
        }
    }

    // What the Register-ZbxPassiveProxy* commands register while the session runs. The proxy is built once, with handlers
    // that answer from here, so a scriptblock registered after the start answers the next request.
    private sealed class Registered
    {
        private readonly Lock _gate = new();
        private readonly List<ZabbixProxyDataCallback> _providers = [];
        private ZabbixPassiveProxyConfigurationCallback? _config;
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

        public void AddProvider(ZabbixProxyDataCallback provider)
        {
            lock (_gate) _providers.Add(provider);
        }

        // Nothing registered accepts the configuration, as a proxy without OnConfiguration does.
        public ValueTask<ZabbixProxyConfigurationVerdict> ConfigAsync(ZabbixProxyConfiguration incoming, ZabbixProxyConfiguration held, CancellationToken cancellationToken)
            => Config is { } config ? config(incoming, held, cancellationToken) : ValueTask.FromResult(ZabbixProxyConfigurationVerdict.Accepted);

        // Nothing registered answers an empty data object, as a proxy without OnStatistics does.
        public async ValueTask<ZabbixServerStatistics?> StatsAsync(ZabbixProxyStatisticsRequest request, CancellationToken cancellationToken)
            => Stats is { } stats ? Statistics(await stats(request, cancellationToken).ConfigureAwait(false)) : null;

        // Nothing registered answers an empty data object, as a proxy without OnQueue does.
        public async ValueTask<long?> QueueAsync(ZabbixProxyStatisticsRequest request, CancellationToken cancellationToken)
            => Stats is { } stats && await stats(request, cancellationToken).ConfigureAwait(false) is { } count ? LanguagePrimitives.ConvertTo<long>(count) : null;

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
