// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Diagnostics;
using Community.Zabbix.Listening;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Proxy;

/// <summary>
/// Defines the proxy layer's log events. Ids 7000–7099: 700x the
/// configuration, 701x history and the server's tasks, 702x the trapper's admission, 703x the loops and the passive
/// conversations, 704x pages the server refuses for their content.
/// </summary>
internal static partial class ProxyLog
{
    // ----- 700x: the configuration ---------------------------------------------------------------------------------

    /// <summary>The server handed the proxy a configuration (a full sync or a delta), now merged and held.</summary>
    [LoggerMessage(EventId = 7000, Level = LogLevel.Information, Message = "Proxy {Proxy} holds configuration revision {Revision} (full sync {FullSync}): {Hosts} host(s), {Items} item(s)")]
    public static partial void ProxyConfigReceived(ILogger logger, string proxy, long revision, bool fullSync, int hosts, int items);

    /// <summary>The configuration exchange failed (unreachable, a bad frame); the held configuration stays.</summary>
    [LoggerMessage(EventId = 7001, Level = LogLevel.Warning, Message = "Proxy {Proxy} could not pull its configuration; keeping revision {Revision}")]
    public static partial void ProxyConfigPullFailed(ILogger logger, string proxy, long revision, Exception exception);

    /// <summary>
    /// The server answered the configuration request with a refusal: nothing was received. Its reason is the server's own
    /// text, classified <see cref="ZabbixDataClassifications.PeerText"/>, which a logger without redaction drops and
    /// writes as <c>(null)</c>: the message says where the reason is kept, so that line still tells its reader what to do.
    /// </summary>
    [LoggerMessage(EventId = 7002, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the server (version {ServerVersion}) refused configuration to proxy version {Version}. The proxy's Status.LastRefusal holds the server's reason; the log writes it only where redaction is set up (SetZabbixRedactors), as it is the server's own text: {Info}")]
    public static partial void ProxyConfigRefused(ILogger logger, string proxy, string version, string serverVersion, [ZabbixPeerText] string info);

    /// <summary>The server's refusal named its version; the proxy now announces it, because config is served only to the server's own major.minor.</summary>
    [LoggerMessage(EventId = 7003, Level = LogLevel.Information, Message = "Proxy {Proxy} now announces protocol version {Version} (was {Previous}): the server runs {ServerVersion}")]
    public static partial void ProxyVersionAdopted(ILogger logger, string proxy, string version, string previous, string serverVersion);

    // ----- 701x: history -------------------------------------------------------------------------------------------

    /// <summary>A page of history went to the server (active) or to the server's pull (passive), and the server answered.</summary>
    [LoggerMessage(EventId = 7010, Level = LogLevel.Debug, Message = "Proxy {Proxy} sent {Count} value(s) (ids to {LastId}, more {More}): {Response}, upload {Upload}")]
    public static partial void ProxyDataSent(ILogger logger, string proxy, int count, long lastId, bool more, string response, string upload);

    /// <summary>The server refused a page; it stays held and is sent again (the upstream proxy keeps it until its offline buffer ages it).</summary>
    [LoggerMessage(EventId = 7011, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the server refused a page of {Count} value(s); it is kept and sent again. The log writes the server's reason only where redaction is set up (SetZabbixRedactors), as it is the server's own text: {Info}")]
    public static partial void ProxyUploadRefused(ILogger logger, string proxy, int count, [ZabbixPeerText] string info);

    /// <summary>The server has disabled history uploads: the proxy holds its history and asks, without history, until they are enabled.</summary>
    [LoggerMessage(EventId = 7012, Level = LogLevel.Warning, Message = "Proxy {Proxy} holds its history: the server has disabled uploads ({Info})")]
    public static partial void ProxyUploadHeld(ILogger logger, string proxy, [ZabbixPeerText] string info);

    /// <summary>The server has enabled uploads again.</summary>
    [LoggerMessage(EventId = 7013, Level = LogLevel.Information, Message = "Proxy {Proxy} resumes uploading: the server has enabled uploads")]
    public static partial void ProxyUploadResumed(ILogger logger, string proxy);

    /// <summary>Stored values whose item left the configuration before they were sent: they cannot be sent by item id.</summary>
    [LoggerMessage(EventId = 7014, Level = LogLevel.Warning, Message = "Proxy {Proxy} dropped {Count} stored value(s) whose item is no longer in its configuration")]
    public static partial void ProxyValuesUnmapped(ILogger logger, string proxy, int count);

    /// <summary>The server's acknowledgement carried tasks (remote commands, checks now); this proxy does not execute them.</summary>
    [LoggerMessage(EventId = 7015, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the server sent {Count} task(s); this proxy does not execute tasks")]
    public static partial void ProxyTasksIgnored(ILogger logger, string proxy, int count);

    /// <summary>A page could not be exchanged (unreachable, a bad frame); it stays leased, with its ids, for the next turn.</summary>
    [LoggerMessage(EventId = 7016, Level = LogLevel.Warning, Message = "Proxy {Proxy} could not send a page of {Count} value(s); it is kept and sent again")]
    public static partial void ProxyUploadFailed(ILogger logger, string proxy, int count, Exception exception);

    /// <summary>
    /// A registered <see cref="ZabbixProxyDataCallback"/> threw; its page is skipped for this turn, the others still run, and
    /// the next turn asks it again. A refusal (a caller's callback may throw one) is its classified words, never the
    /// exception (<see cref="ZabbixLoggableFailure"/>).
    /// </summary>
    public static void ProxyProviderFailed(ILogger logger, string proxy, Exception failure)
    {
        Exception? exception = ZabbixLoggableFailure.Of(failure, out string detail);
        ProxyProviderFailed(logger, proxy, exception, detail);
    }

    [LoggerMessage(EventId = 7017, Level = LogLevel.Warning, Message = "Proxy {Proxy}: a data provider failed and was skipped for this turn: {Detail}")]
    private static partial void ProxyProviderFailed(ILogger logger, string proxy, Exception? exception, [ZabbixPeerText] string detail);

    /// <summary>
    /// A registered <see cref="ZabbixProxyTaskCallback"/> threw running a task the server sent; a remote command's failure
    /// is reported back as its result. A refusal (a caller's callback may throw one) is its classified words, never the
    /// exception (<see cref="ZabbixLoggableFailure"/>).
    /// </summary>
    public static void ProxyTaskHandlerFailed(ILogger logger, string proxy, ZabbixProxyTaskType type, Exception failure)
    {
        Exception? exception = ZabbixLoggableFailure.Of(failure, out string detail);
        ProxyTaskHandlerFailed(logger, proxy, type, exception, detail);
    }

    [LoggerMessage(EventId = 7018, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the task handler failed on a type {Type} task: {Detail}")]
    private static partial void ProxyTaskHandlerFailed(ILogger logger, string proxy, ZabbixProxyTaskType type, Exception? exception, [ZabbixPeerText] string detail);

    /// <summary>
    /// The tasks store did not keep a task's result (full under its policy, or closed): the server is never told the task ran.
    /// Warning, as a store's own drops are (2100): the store's policy chose the loss.
    /// </summary>
    [LoggerMessage(EventId = 7019, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the result of a type {Type} task was not kept: the tasks store is full or closed")]
    public static partial void ProxyTaskResultDropped(ILogger logger, string proxy, ZabbixProxyTaskType type);

    // ----- 702x: admission -----------------------------------------------------------------------------------------

    /// <summary>A trapped value was refused by Zabbix's own rules (item type, allowed hosts, a disabled item): upstream logs the same per value; this once per host, key and reason an hour, every one counted (<c>zabbix.proxy.values</c>, refused).</summary>
    /// <summary>A remote command came past its time to live (queued behind a long one, or delayed): it was not run, and its result says it expired.</summary>
    [LoggerMessage(EventId = 7021, Level = LogLevel.Warning, Message = "Proxy {Proxy}: a type {Type} task expired before it ran; it was reported as expired")]
    public static partial void ProxyTaskExpired(ILogger logger, string proxy, ZabbixProxyTaskType type);

    /// <summary>The server sent tasks as the proxy stopped: they were not run, and the server waits for them until their time to live.</summary>
    [LoggerMessage(EventId = 7022, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the server sent {Count} task(s) as the proxy stopped; they were not run")]
    public static partial void ProxyTasksDroppedAtStop(ILogger logger, string proxy, int count);

    /// <summary>The proxy stopped with values in an in-memory store: they are lost, and counted (<see cref="ZabbixComponentStatus.AbandonedCount"/>).</summary>
    [LoggerMessage(EventId = 7023, Level = LogLevel.Warning, Message = "Proxy {Proxy} stopped with {Count} value(s) the server never took. Its store is in memory, so they are lost; a durable store (UseEntityFrameworkStore) keeps them for the next start")]
    public static partial void ProxyValuesAbandoned(ILogger logger, string proxy, int count);

    /// <summary>Server tasks exceeded the runner's finite count or estimated-memory budget and were not queued.</summary>
    [LoggerMessage(EventId = 7024, Level = LogLevel.Warning, Message = "Proxy {Proxy}: {Count} server task(s) did not fit the task queue's limits of {MaxTasks} tasks and {MaxBytes} estimated bytes; remote commands were reported failed")]
    public static partial void ProxyTasksDroppedAtCapacity(ILogger logger, string proxy, int count, int maxTasks, long maxBytes);

    /// <summary>A peer that is not one of a passive proxy's servers sent one of the server's requests; it was answered <c>failed</c>.</summary>
    [LoggerMessage(EventId = 7035, Level = LogLevel.Warning, Message = "Proxy {Proxy} refused {Request} from {Peer}: it is not one of the proxy's servers")]
    public static partial void ProxyServerRequestRefused(ILogger logger, string proxy, string request, string peer);

    [LoggerMessage(EventId = 7020, Level = LogLevel.Warning, Message = "Proxy {Proxy} cannot process an item on host \"{Host}\" from {Peer}: {Reason}. The log writes the item's key only where redaction is set up (SetZabbixRedactors), as a key's parameters can hold a secret: {Key}")]
    public static partial void ProxyValueRefused(ILogger logger, string proxy, string host, [ZabbixItemKeyData] string key, string peer, string reason);

    // ----- 703x: loops and conversations ---------------------------------------------------------------------------

    /// <summary>A proxy loop met a failure that is not a transient exchange or server failure (a defect) and has stopped; stopping the proxy surfaces it.</summary>
    [LoggerMessage(EventId = 7030, Level = LogLevel.Error, Message = "Proxy {Proxy}: the {Loop} loop faulted and has stopped")]
    public static partial void ProxyLoopFaulted(ILogger logger, string proxy, string loop, Exception exception);

    /// <summary>
    /// A passive conversation with the server ended without its acknowledgement; what it carried is kept. The reason is the
    /// SDK's own words; a refusal, bare or inside <paramref name="failure"/>, is its classified words, never the exception
    /// (<see cref="ZabbixLoggableFailure"/>).
    /// </summary>
    public static void ProxyConversationFailed(ILogger logger, string proxy, string request, string? peer, string reason, Exception? failure = null)
    {
        string detail = "";
        Exception? exception = failure is null ? null : ZabbixLoggableFailure.Of(failure, out detail);
        ProxyConversationFailed(logger, proxy, request, peer ?? ListenerLog.UnknownPeer, reason, exception, detail);
    }

    /// <summary>The server answered a passive conversation with a refusal: its <c>info</c> is the classified detail.</summary>
    public static void ProxyConversationRefused(ILogger logger, string proxy, string request, string? peer, string info)
        => ProxyConversationFailed(logger, proxy, request, peer ?? ListenerLog.UnknownPeer, "refused", null, info);

    [LoggerMessage(EventId = 7031, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the {Request} conversation with {Peer} failed ({Reason}): {Detail}")]
    private static partial void ProxyConversationFailed(ILogger logger, string proxy, string request, string peer, string reason, Exception? exception, [ZabbixPeerText] string detail);

    /// <summary>A registered <see cref="ZabbixPassiveProxyConfigurationCallback"/> vetoed an incoming configuration; the held configuration is kept.</summary>
    [LoggerMessage(EventId = 7032, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the configuration handler vetoed revision {Revision}: {Reason}")]
    public static partial void ProxyConfigVetoed(ILogger logger, string proxy, long revision, string reason);

    /// <summary>
    /// A registered <see cref="ZabbixProxyStatisticsCallback"/> threw answering <c>zabbix.stats</c>; the reply carries no data,
    /// and the next request asks it again. A refusal (a caller's callback may throw one) is its classified words, never the
    /// exception (<see cref="ZabbixLoggableFailure"/>).
    /// </summary>
    public static void ProxyStatsProviderFailed(ILogger logger, string proxy, Exception failure)
    {
        Exception? exception = ZabbixLoggableFailure.Of(failure, out string detail);
        ProxyStatsProviderFailed(logger, proxy, exception, detail);
    }

    [LoggerMessage(EventId = 7033, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the stats provider failed: {Detail}")]
    private static partial void ProxyStatsProviderFailed(ILogger logger, string proxy, Exception? exception, [ZabbixPeerText] string detail);

    /// <summary>
    /// A registered <see cref="ZabbixPassiveProxyConfigurationCallback"/> threw on an incoming configuration; the server is
    /// answered "failed" and pushes again, and the held configuration is kept. A refusal (a caller's callback may throw one)
    /// is its classified words, never the exception (<see cref="ZabbixLoggableFailure"/>).
    /// </summary>
    public static void ProxyConfigHandlerFailed(ILogger logger, string proxy, long revision, Exception failure)
    {
        Exception? exception = ZabbixLoggableFailure.Of(failure, out string detail);
        ProxyConfigHandlerFailed(logger, proxy, revision, exception, detail);
    }

    [LoggerMessage(EventId = 7034, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the configuration handler failed on revision {Revision}; the held configuration is kept: {Detail}")]
    private static partial void ProxyConfigHandlerFailed(ILogger logger, string proxy, long revision, Exception? exception, [ZabbixPeerText] string detail);

    /// <summary>
    /// A passive proxy's server has asked it for tasks for a while and never sent the configuration: the sign of a proxy
    /// that announces a version other than the server's major.minor, which the server never configures and never tells.
    /// </summary>
    [LoggerMessage(EventId = 7036, Level = LogLevel.Warning, Message = "Proxy {Proxy}: the server has asked for tasks for {Seconds} s and never sent the configuration. A server configures only a passive proxy of its own major.minor and does not say so to any other; this proxy announces {Version}. Announce the server's version (WithVersion, Start-ZbxPassiveProxy -Version), unless the server's ProxyConfigFrequency is longer than that")]
    public static partial void ProxyNeverConfigured(ILogger logger, string proxy, string version, int seconds);

    // ----- 704x: pages the server refuses for their content -------------------------------------------------------

    /// <summary>
    /// The server refused a page of one caller kind on its own while it took the proxy's history (or its probe): it cannot
    /// read the rows and would refuse them for ever, so they are dropped rather than holding the data behind them.
    /// </summary>
    [LoggerMessage(EventId = 7040, Level = LogLevel.Error, Message = "Proxy {Proxy} dropped {Count} {Kind} row(s) the server refused on their own: {Info}")]
    public static partial void ProxyPageInvalid(ILogger logger, string proxy, int count, string kind, [ZabbixPeerText] string info);
}
