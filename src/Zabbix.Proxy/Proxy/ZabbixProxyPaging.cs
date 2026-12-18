// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using Community.Zabbix.Hosting;
using Community.Zabbix.Listening;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Proxy;

/// <summary>
/// What the active and the passive proxy share: the trapper's intake by Zabbix's rules, a page cut from the store's
/// acknowledged face, and one fault contract for their loops and conversations.
/// </summary>
internal static class ZabbixProxyPaging
{
    /// <summary>
    /// The fault contract. A failure of the exchange (the wire's own <c>ZabbixFrames.IsExchangeFailure</c>: socket, I/O,
    /// TLS, frame, deadline), a reply that is not the protocol's JSON, the server's refusal, or the
    /// store's database is <b>transient</b>: it is logged, what was in flight stays held, and the next cycle tries again —
    /// the upstream proxy's datasender and configuration syncer do the same, forever. Anything else is a defect: the loop
    /// logs it (7030) and stops, and stopping the proxy surfaces it. Cancellation by the caller is neither.
    /// </summary>
    public static bool IsTransient(Exception failure, CancellationToken stopping)
        => Protocol.ZabbixFrames.IsExchangeFailure(failure) || failure is JsonException or ZabbixProxyRefusedException or DbException or Polly.ExecutionRejectedException
           || (failure is OperationCanceledException && !stopping.IsCancellationRequested);

    /// <summary>
    /// What an active proxy's Upload pipeline may retry before a caller's <c>ShouldHandle</c> is asked: a turn that failed
    /// under <see cref="IsTransient"/>. Its pages stay leased with their ids, so a turn sent again is de-duplicated by the
    /// server's <c>last_id</c>. A defect, and the loop's own stop, are not retried.
    /// </summary>
    public static bool UploadGate(in Polly.Retry.RetryPredicateArguments<object> arguments)
        => arguments.Outcome.Exception is { } failure && !arguments.Context.CancellationToken.IsCancellationRequested
           && IsTransient(failure, arguments.Context.CancellationToken);

    /// <summary>Runs a loop under the contract: a defect is logged before the task faults with it.</summary>
    public static async Task RunAsync(string loop, Func<CancellationToken, Task> body, ILogger logger, string proxy, CancellationToken stopping)
    {
        try
        {
            await body(stopping).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // stopped
        }
        catch (Exception failure)
        {
            ProxyLog.ProxyLoopFaulted(logger, proxy, loop, failure);
            throw;
        }
    }

    /// <summary>The <c>request</c> of a frame, read without materialising the rest; empty when it is not a JSON object with one.</summary>
    public static string KindOf(ReadOnlyMemory<byte> payload)
    {
        var reader = new Utf8JsonReader(payload.Span);
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return string.Empty;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool isRequest = reader.ValueTextEquals("request"u8);
                if (!reader.Read()) return string.Empty;
                if (isRequest) return reader.TokenType == JsonTokenType.String ? reader.GetString() ?? string.Empty : string.Empty;
                reader.Skip();
            }
        }
        catch (JsonException)
        {
            // not JSON: the trapper answers it as such
        }
        return string.Empty;
    }

    /// <summary>
    /// Hands a sender's or an agent's frame to a trapper whose writer admits by <paramref name="admission"/> for this
    /// request's peer, and which resolves an agent's item ids through the same configuration and de-duplicates its values
    /// by <paramref name="sessions"/> (without them every row of a 7.x agent would fail while answered <c>success</c>).
    /// </summary>
    public static ValueTask<ReadOnlyMemory<byte>> TrapAsync(ZabbixRequest request, string kind, ZabbixProxyAdmission admission, ZabbixAgentSessions sessions, ZabbixStore<ZabbixValue> store,
        string proxy, TimeProvider time, ILoggerFactory loggers, IMeterFactory? meters, ILogger logger, ZabbixProxyTelemetry telemetry, CancellationToken cancellationToken)
    {
        IPAddress? peer = (request.Peer as IPEndPoint)?.Address;
        ZabbixProxyTrapRequest source = string.Equals(kind, "agent data", StringComparison.Ordinal) ? ZabbixProxyTrapRequest.AgentData : ZabbixProxyTrapRequest.SenderData;
        // A trapper per request: its writer carries this request's peer and kind (ZabbixProxyAdmission.For); it is a few
        // fields, and its counter is the meter factory's cached instrument.
        var trapper = new ZabbixTrapper(admission.CreateWriter(store, source, peer, ZabbixProxyAdmissionLogging.Refused(logger, proxy, peer, telemetry)),
            new AgentItems(admission.Configuration, sessions), loggers, time, meters);
        return trapper.Handler(request, cancellationToken);
    }

    /// <summary>An agent's items and sessions as the proxy holds them: its configuration, its session table.</summary>
    private sealed class AgentItems(ZabbixProxyConfiguration config, ZabbixAgentSessions sessions) : IZabbixAgentItems
    {
        public bool TryGetHost(string host, out ulong hostId)
        {
            bool found = config.HostsByName.TryGetValue(host, out ZabbixProxyConfigurationHost? known);
            hostId = known?.HostId.Value ?? 0UL;
            return found;
        }

        public bool TryGetItem(ulong itemId, [NotNullWhen(true)] out string? host, out ZabbixItemKey key)
        {
            host = null;
            key = default;
            return config.Items.TryGetValue(itemId, out ZabbixProxyConfigurationItem? item) && config.Hosts.TryGetValue(item.HostId, out ZabbixProxyConfigurationHost? owner)
                   && ZabbixItemKey.TryParse(item.Key, out key) && (host = owner.HostName) is not null;
        }

        public ZabbixAgentSession? Session(ulong hostId, string session) => sessions.Get(hostId, session);
    }

    /// <summary>The request an active agent sends between its <c>active checks</c>: taken without a reply, as upstream's trapper takes it.</summary>
    public const string Heartbeat = "active check heartbeat";

    /// <summary>
    /// Answers <c>active checks</c> from the configuration the proxy already holds, so an agent can poll a passive
    /// proxy directly. The shape and the refusals are
    /// <c>zbxtrapper/active.c</c>'s <c>send_list_of_active_checks</c>: <c>{"response":"success","config_revision":…,
    /// "data":[{"itemid":…,"key":…,"delay":…,"lastlogsize":0,"mtime":0,"timeout":…}]}</c>, or <c>{"response":"failed",
    /// "info":"host [%s] not found"}</c> / <c>"host \"%s\" not monitored"</c>. Upstream also tracks a per-agent session so a
    /// repeat with the same revision gets no <c>data</c> at all; this proxy answers every call in full: a larger reply than
    /// upstream's, not a wrong one, and no per-agent session store to own for it. A host the configuration doesn't know is
    /// offered to the server's autoregistration (<paramref name="autoregistrations"/>), at the address it names
    /// (<c>ip</c>) or the connection's, as upstream offers it; a proxy that holds no configuration yet offers none, since it
    /// can't tell an unknown host from one it hasn't pulled.
    /// </summary>
    public static ReadOnlyMemory<byte> ActiveChecks(ZabbixRequest request, ZabbixProxyConfiguration config, ZabbixProxyAutoregistrations autoregistrations,
        ZabbixStore<ZabbixProxyAutoregistrationItem> autoregistrationStore)
    {
        ZabbixActiveChecksRequest? ask;
        try
        {
            ask = JsonSerializer.Deserialize(request.Payload.Span, ZabbixActiveAgentJson.Default.ZabbixActiveChecksRequest);
        }
        catch (JsonException failure)
        {
            return ActiveChecksFailed(failure.Message);
        }
        if (ask?.Host is not { Length: > 0 } host) return ActiveChecksFailed("no host name was sent");
        if (!config.HostsByName.TryGetValue(host, out ZabbixProxyConfigurationHost? found))
        {
            IPAddress? address = IPAddress.TryParse(ask.IP, out IPAddress? named) ? named : (request.Peer as IPEndPoint)?.Address;
            if (config.ConfigurationRevision != 0 && address is not null)
                autoregistrations.Offer(host, ask.HostMetadata, address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address, ask.Port is >= 0 and <= ushort.MaxValue ? ask.Port : null,
                    autoregistrationStore);
            return ActiveChecksFailed($"host \"{host}\" is not in the configuration");
        }
        if (found.Status != ZabbixHostStatus.Enabled) return ActiveChecksFailed($"host \"{host}\" not monitored");

        var assignments = new List<ZabbixItemAssignment>();
        foreach (ZabbixProxyConfigurationItem item in config.ItemsByHost.GetValueOrDefault(found.HostId, []))
        {
            if (item.Type == ZabbixItemType.ZabbixActive && item.Status == ZabbixItemStatus.Active)
            {
                // Key, delay and timeout with the host's user macros resolved, as zbx_dc_expand_user_and_func_macros does
                // (the protocol's "key": "item key with expanded macros"), {HOST.HOST} and {HOST.NAME} too; an item without
                // its own timeout carries the proxy's agent timeout (dbconfig.c timeout_orig), and none is sent only while
                // the server has sent none (the agent's own Timeout then applies).
                ZabbixInterval delay = ZabbixInterval.FromReply(ZabbixProxyAdmission.ResolveMacros(item.Delay.ToString(), found, config));
                ZabbixDuration? held = item.Timeout ?? config.AgentTimeout;
                ZabbixDuration? timeout = held is { } text ? ZabbixDuration.FromReply(ZabbixProxyAdmission.ResolveMacros(text.ToString(), found, config)) : null;
                ZabbixItemKey key = ZabbixItemKey.FromReply(ZabbixProxyAdmission.ResolveMacros(item.Key.ToString(), found, config));
                assignments.Add(new ZabbixItemAssignment(item.ItemId, key, delay, timeout));
            }
        }
        var response = new ZabbixActiveChecksResponse("success", assignments, config.ConfigurationRevision, null);
        return JsonSerializer.SerializeToUtf8Bytes(response, ZabbixActiveAgentJson.Default.ZabbixActiveChecksResponse);
    }

    private static ReadOnlyMemory<byte> ActiveChecksFailed(string info)
        => JsonSerializer.SerializeToUtf8Bytes(new ZabbixActiveChecksResponse("failed", null, null, info), ZabbixActiveAgentJson.Default.ZabbixActiveChecksResponse);

    /// <summary>
    /// Answers <c>zabbix.stats</c> (<c>zbxtrapper/trapper.c</c>'s stats family): the internal statistics the builder's
    /// <c>OnStatistics</c> answers, written as the wire client reads them (<see cref="ZabbixWireJson"/>), or for
    /// <c>"type":"queue"</c> the count its <c>OnQueue</c> answers, beside <c>response</c> at the reply's root
    /// (<c>{"response":"success","queue":N}</c>), as the server's trapper writes it. This SDK keeps no internal counters
    /// of its own to report — unlike the upstream C proxy, whose <c>zbx_zabbix_stats_get</c> reads process-table gauges this
    /// managed host has no equivalent of — so with no handler, or one that answers <see langword="null"/>, the proxy still
    /// answers <c>success</c> with an empty <c>data</c>, as a real proxy does for a permitted caller it has nothing to say to.
    /// A handler that throws is logged (7033) and the reply carries no data.
    /// </summary>
    public static async ValueTask<ReadOnlyMemory<byte>> StatsAsync(ZabbixRequest request, ZabbixProxyStatisticsCallback? onStatistics, ZabbixProxyQueueCallback? onQueue, ILogger logger,
        string proxy, CancellationToken cancellationToken)
    {
        ZabbixProxyStatisticsRequest asked = ZabbixProxyStatisticsRequest.Read(request.Payload.Span, request.Peer);
        ZabbixServerStatistics? statistics = null;
        long? queue = null;
        try
        {
            if (asked.Type == ZabbixProxyStatisticsType.Queue)
            {
                if (onQueue is not null) queue = await onQueue(asked, cancellationToken).ConfigureAwait(false);
            }
            else if (onStatistics is not null)
            {
                statistics = await onStatistics(asked, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            ProxyLog.ProxyStatsProviderFailed(logger, proxy, failure);
        }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("response"u8, "success"u8);
            if (queue is { } count)
            {
                writer.WriteNumber("queue"u8, count);                                       // at the root, as trapper.c answers a queue
            }
            else
            {
                writer.WritePropertyName("data"u8);
                if (statistics is not null) JsonSerializer.Serialize(writer, statistics, ZabbixServerWireJson.Default.ZabbixServerStatistics);   // its additional fields beside its members
                else
                {
                    writer.WriteStartObject();
                    writer.WriteEndObject();
                }
            }
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    /// <summary>
    /// Leases up to <paramref name="size"/> more entries into <paramref name="page"/> without waiting, and maps the page to
    /// <c>history data</c> by item id; an entry whose item left the configuration cannot be sent and is counted.
    /// </summary>
    public static (List<ZabbixProxyHistoryItem> History, int Unmapped) Fill(List<ZabbixStoreEntry<ZabbixValue>> page, int size, ZabbixStore<ZabbixValue> store, ZabbixProxyConfiguration config)
    {
        while (page.Count < size && store.TryLease(out ZabbixStoreEntry<ZabbixValue> entry)) page.Add(entry);
        var history = new List<ZabbixProxyHistoryItem>(page.Count);
        int unmapped = 0;
        foreach (ZabbixStoreEntry<ZabbixValue> entry in page)
        {
            ZabbixValue value = entry.Record;
            if (config.ItemsByKey.TryGetValue((value.HostName, value.Key.ToString()), out ZabbixProxyConfigurationItem? item))
                history.Add(new ZabbixProxyHistoryItem(entry.Sequence, item.ItemId, value.Instant, value.Value, value.IsSupported ? null : ZabbixItemState.NotSupported));
            else
                unmapped++;
        }
        return (history, unmapped);
    }

    /// <summary>
    /// Whether more is held behind a page, and <c>proxy_delay</c>: how many seconds the oldest value left behind has waited
    /// since it was stored (upstream <c>zbx_proxy_get_delay</c>: now − <c>write_clock</c> of the first record after the page).
    /// </summary>
    public static (bool More, long Delay) Behind(ZabbixStore<ZabbixValue> store, TimeProvider time)
        => store.TryPeek(out ZabbixStoreEntry<ZabbixValue> next)
            ? (true, Math.Max(0, (long)(time.GetUtcNow() - next.Timestamp).TotalSeconds))
            : (false, 0);

    /// <summary>
    /// Leases up to <paramref name="size"/> more entries into <paramref name="page"/> without waiting, and maps every entry
    /// to its wire shape with <paramref name="map"/>: the discovery, auto-registration, interface-availability and task-
    /// result kinds, which (unlike <see cref="Fill"/>'s history) carry no configuration mapping — every leased entry goes
    /// out as-is.
    /// </summary>
    public static List<TWire> FillSimple<T, TWire>(List<ZabbixStoreEntry<T>> page, int size, ZabbixStore<T> store, Func<T, TWire> map)
    {
        while (page.Count < size && store.TryLease(out ZabbixStoreEntry<T> entry)) page.Add(entry);
        var wire = new List<TWire>(page.Count);
        foreach (ZabbixStoreEntry<T> entry in page) wire.Add(map(entry.Record));
        return wire;
    }

    /// <summary>Whether more is held behind a page of <typeparamref name="T"/>, and how old the oldest of it is.</summary>
    public static (bool More, long Delay) Behind<T>(ZabbixStore<T> store, TimeProvider time)
        => store.TryPeek(out ZabbixStoreEntry<T> next)
            ? (true, Math.Max(0, (long)(time.GetUtcNow() - next.Timestamp).TotalSeconds))
            : (false, 0);

    // ----- providers and task handlers: the extension point every proxy host shares (Register-Zbx*ProxyDataProvider) ------

    /// <summary>
    /// Asks every provider in <paramref name="providers"/> for a page and merges the answers (<see cref="ZabbixProxyDataProviders"/>,
    /// the public type both proxy hosts and a caller composing its own turn over <see cref="ZabbixProxyUplink"/> share). A
    /// provider that throws is logged (7017) and skipped — one caller's scriptblock must not stop the turn any more than
    /// a bad store entry does (the same transient discipline as <see cref="IsTransient"/>'s callers).
    /// </summary>
    public static async ValueTask<ZabbixProxyDataPage> AskProvidersAsync(ZabbixProxyDataPage page, IReadOnlyList<ZabbixProxyDataCallback> providers, ZabbixProxyConfiguration config,
        ILogger logger, string proxy, CancellationToken cancellationToken)
    {
        if (providers.Count == 0) return page;
        IReadOnlyList<ZabbixProxyDataPage> provided = await ZabbixProxyDataProviders.AskAsync(providers, config,
            failure => ProxyLog.ProxyProviderFailed(logger, proxy, failure), cancellationToken).ConfigureAwait(false);
        return ZabbixProxyDataProviders.Merge(page, provided);
    }

    /// <summary>The result of a remote command that expired before it ran, in upstream's words.</summary>
    internal const string ExpiredCommand = "The remote command has been expired.";

    /// <summary>
    /// Runs <paramref name="handler"/> over every task in <paramref name="response"/> (<see cref="ZabbixProxyResponse.Tasks"/>),
    /// writing each result to <paramref name="tasksStore"/> for the next turn to upload, and nothing for a task the handler
    /// answers <see langword="null"/>: a check-now task has no result in Zabbix's protocol (<c>tm_process_check_now</c>,
    /// <c>src/zabbix_proxy/taskmanager/taskmanager_proxy.c</c> 7.0:194). A handler failure is logged (7018); a remote
    /// command's is reported back as a failed <see cref="ZabbixProxyTaskResult"/> rather than dropped, so the server is told
    /// the command did not run (<c>tm_execute_remote_command</c>, 7.0:64-89), and a task with no result gets none. With no
    /// handler the tasks are only logged (7015).
    /// </summary>
    public static async Task HandleTasksAsync(ZabbixProxyResponse response, ZabbixProxyTaskCallback? handler, ZabbixStore<ZabbixProxyTaskResult> tasksStore,
        ILogger logger, string proxy, CancellationToken cancellationToken, TimeProvider? time = null)
    {
        if (response.TaskCount == 0) return;
        if (handler is null)
        {
            ProxyLog.ProxyTasksIgnored(logger, proxy, response.TaskCount);
            return;
        }
        foreach (ZabbixProxyTask task in response.Tasks ?? [])
        {
            ZabbixProxyTaskResult? result;
            // A remote command past its time to live is not run, as upstream's task manager answers it: queued behind a long
            // one, it would otherwise run after the server stopped waiting for it.
            if (task.Type == ZabbixProxyTaskType.RemoteCommand && task.Ttl > TimeSpan.Zero && task.Clock + task.Ttl < (time ?? TimeProvider.System).GetUtcNow())
            {
                ProxyLog.ProxyTaskExpired(logger, proxy, task.Type);
                if (!tasksStore.TryWrite(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, ZabbixProxyTaskResultStatus.Failed, ExpiredCommand, task.ParentTaskId ?? 0UL)))
                    ProxyLog.ProxyTaskResultDropped(logger, proxy, task.Type);
                continue;
            }
            try
            {
                result = await handler(task, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                ProxyLog.ProxyTaskHandlerFailed(logger, proxy, task.Type, failure);
                result = task.Type == ZabbixProxyTaskType.RemoteCommand
                    ? new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, ZabbixProxyTaskResultStatus.Failed, failure.Message, task.ParentTaskId ?? 0UL)
                    : null;
            }
            if (result is null) continue;                                                  // a task with no result: nothing to upload
            // TryWrite, not the awaited WriteAsync: a full store's refusal is a dropped result, logged, never a task runner
            // waiting on the uploads to make room (and the channel's WriteAsync path can run a blocked reader's
            // continuation, the upload loop's, inline). TryWrite applies the same refusal/drop policy synchronously.
            if (!tasksStore.TryWrite(result)) ProxyLog.ProxyTaskResultDropped(logger, proxy, task.Type);
        }
    }
}
