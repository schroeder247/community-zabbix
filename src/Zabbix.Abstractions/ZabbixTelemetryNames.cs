// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>
/// Provides the names under which the SDK publishes its telemetry, by layer. Every activity source and meter is named
/// under <see cref="Prefix"/>, so an application subscribes once with <c>AddSource(ZabbixTelemetryNames.Subscription)</c>
/// and <c>AddMeter(ZabbixTelemetryNames.Subscription)</c> and a layer added later is picked up without a new line (the
/// OpenTelemetry SDK matches the wildcard for nested names, as of 1.18.0). The library publishes only; the application
/// chooses collection and export.
/// </summary>
/// <remarks>
/// <para>
/// The nested classes hold every name the SDK writes under its own <c>zabbix.</c> prefix, and the OpenTelemetry
/// conventions' instrument the API client records: <see cref="Instruments"/>, <see cref="Tags"/>, <see cref="Events"/>
/// and <see cref="Spans"/>. They are part of the SDK's contract: a dashboard, an alert or a test filters by them, so a
/// name changes only in a major version. The attributes an OpenTelemetry convention defines (<c>server.address</c>,
/// <c>error.type</c>, <c>rpc.method</c>, <c>network.type</c>, <c>tls.protocol.version</c>) keep the convention's names
/// and are not repeated here.
/// </para>
/// <para>
/// Log events are source-generated per layer (a <c>{Layer}Log</c> beside its layer), and each package owns one block of
/// ids: 1000–1999 the wire (<c>WireLog</c>: 10xx the sender, 11xx the exchange, 12xx the getter, 13xx the server wire);
/// 2000–3999 the agent package (<c>StoreLog</c> 20xx–21xx, <c>AgentLog</c> 30xx and up); 4000–5999 the API client
/// (<c>ApiLog</c> 40xx, <c>TreeLog</c> 50xx); 6000–7999 the proxy package (<c>ListenerLog</c> 60xx and up,
/// <c>ProxyLog</c> 70xx); 8000–8999 the .NET applications package (<c>DotNetLog</c>); 14000–14999 the PowerShell modules. An id never moves once released and is never reused.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The names are grouped by kind in nested static classes of constants, as the OpenTelemetry semantic conventions' own .NET classes and the BCL's grouped name constants are; each holds constants only.")]
public static class ZabbixTelemetryNames
{
    /// <summary>The root every name starts with.</summary>
    public const string Prefix = "Community.Zabbix.";

    /// <summary>The wildcard that subscribes to every layer: <c>Community.Zabbix.*</c>.</summary>
    public const string Subscription = "Community.Zabbix.*";

    /// <summary>The JSON-RPC API client (a span and a duration per call).</summary>
    public const string Api = "Community.Zabbix.Api";

    /// <summary>The framed-TCP exchanges: sender, getter, server wire, proxy uplink, agent traffic.</summary>
    public const string Wire = "Community.Zabbix.Wire";

    /// <summary>The listeners: trapper, passive agent, passive proxy.</summary>
    public const string Listener = "Community.Zabbix.Listener";

    /// <summary>The stores: drops, refusals and discards.</summary>
    public const string Store = "Community.Zabbix.Store";

    /// <summary>The pull plane: history pages and watcher ticks.</summary>
    public const string Tree = "Community.Zabbix.Tree";

    /// <summary>The agents: polls, deliveries, active-check refreshes.</summary>
    public const string Agent = "Community.Zabbix.Agent";

    /// <summary>The proxies: configuration pulls and uploads.</summary>
    public const string Proxy = "Community.Zabbix.Proxy";

    /// <summary>The PowerShell module: one span per command.</summary>
    public const string PowerShell = "Community.Zabbix.PowerShell";

    /// <summary>Provides the names of the instruments the SDK's meters create, by layer.</summary>
    public static class Instruments
    {
        /// <summary>The API client's call duration in seconds, a histogram: <c>rpc.client.call.duration</c>, the OpenTelemetry RPC metrics' name.</summary>
        // Read from the conventions class, which holds every rpc. name the SDK writes, so a later version of the
        // conventions is still one class to change.
        public const string ApiCallDuration = Diagnostics.ZabbixRpcConventions.ClientCallDuration;

        /// <summary>A framed exchange's duration in seconds, connect to reply, a histogram.</summary>
        public const string WireExchangeDuration = "zabbix.wire.exchange.duration";

        /// <summary>Connect-time failovers from one server node to the next, a counter.</summary>
        public const string WireFailovers = "zabbix.wire.failovers";

        /// <summary>Replies that redirected a request to another node, a counter.</summary>
        public const string WireRedirects = "zabbix.wire.redirects";

        /// <summary>How long a listener's connection lived, accept to close, in seconds, a histogram.</summary>
        public const string ListenerConnectionDuration = "zabbix.listener.connection.duration";

        /// <summary>The connections a listener is serving now, an up-down counter.</summary>
        public const string ListenerActiveConnections = "zabbix.listener.active_connections";

        /// <summary>
        /// The connections a listener refused before serving them, a counter: tagged with why
        /// (<see cref="Tags.ListenerRejection"/>) and, as Kestrel's <c>kestrel.rejected_connections</c> is, with the local
        /// endpoint's <c>network.transport</c>, <c>network.type</c>, <c>server.address</c> and <c>server.port</c>.
        /// </summary>
        public const string ListenerRejectedConnections = "zabbix.listener.rejected_connections";

        /// <summary>The connections a listener has queued, waiting for a slot, an up-down counter.</summary>
        public const string ListenerQueuedConnections = "zabbix.listener.queued_connections";

        /// <summary>How long a listener's TLS handshake took, in seconds, a histogram.</summary>
        public const string ListenerTlsHandshakeDuration = "zabbix.listener.tls_handshake.duration";

        /// <summary>The TLS handshakes in progress on a listener, an up-down counter.</summary>
        public const string ListenerActiveTlsHandshakes = "zabbix.listener.active_tls_handshakes";

        /// <summary>The values a trapper took or refused, a counter.</summary>
        public const string ListenerTrapperValues = "zabbix.listener.trapper.values";

        /// <summary>The records a store holds, leased or not, an observable up-down counter.</summary>
        public const string StorePending = "zabbix.store.pending";

        /// <summary>The records a store did not keep, a counter.</summary>
        public const string StoreDropped = "zabbix.store.dropped";

        /// <summary>The records a store's consumer acknowledged, a counter.</summary>
        public const string StoreAcknowledged = "zabbix.store.acknowledged";

        /// <summary>A pull-plane operation's duration in seconds (a history page, a watcher tick), a histogram.</summary>
        public const string TreeOperationDuration = "zabbix.tree.operation.duration";

        /// <summary>The watcher ticks that completed, a counter.</summary>
        public const string TreeWatcherPolls = "zabbix.tree.watcher.polls";

        /// <summary>The watcher ticks that failed and were skipped, a counter.</summary>
        public const string TreeWatcherFailures = "zabbix.tree.watcher.failures";

        /// <summary>The values a watcher's readers lost to their buffers' bounds, a counter.</summary>
        public const string TreeWatcherDropped = "zabbix.tree.watcher.dropped";

        /// <summary>An agent's exchange with its server, in seconds, a histogram.</summary>
        public const string AgentExchangeDuration = "zabbix.agent.exchange.duration";

        /// <summary>The values an agent's send loop took off its store, by what became of them, a counter.</summary>
        public const string AgentValues = "zabbix.agent.values";

        /// <summary>The measurements of an application's meters an agent dropped, a counter.</summary>
        public const string AgentMeterDropped = "zabbix.agent.meter.dropped";

        /// <summary>A proxy's exchange in seconds (a configuration pull or push, a history page, a task pull), a histogram.</summary>
        public const string ProxyOperationDuration = "zabbix.proxy.operation.duration";

        /// <summary>The records through a proxy, by outcome and kind, a counter.</summary>
        public const string ProxyValues = "zabbix.proxy.values";

        /// <summary>A PowerShell command's call to the server, in seconds, a histogram.</summary>
        public const string PowerShellCommandDuration = "zabbix.powershell.command.duration";

        /// <summary>A PowerShell session's start or stop, in seconds, a histogram.</summary>
        public const string PowerShellSessionDuration = "zabbix.powershell.session.duration";

        /// <summary>A PowerShell scriptblock handler's invocation, in seconds, a histogram.</summary>
        public const string PowerShellHandlerDuration = "zabbix.powershell.handler.duration";

        /// <summary>The PowerShell scriptblock handlers' invocations, a counter.</summary>
        public const string PowerShellHandlerInvocations = "zabbix.powershell.handler.invocations";
    }

    /// <summary>Provides the names of the tags the SDK writes under its own prefix, on spans and on measurements.</summary>
    public static class Tags
    {
        /// <summary>An API error reply's code, as a number.</summary>
        public const string ApiErrorCode = "zabbix.api.error.code";

        /// <summary>An API error reply's kind: <c>validation</c>, <c>session_terminated</c>, <c>transient</c>, and others.</summary>
        public const string ApiErrorKind = "zabbix.api.error.kind";

        /// <summary>
        /// How many calls a batch's one request carried (<c>ZabbixBatch</c>), on the span of each of its calls only: a batched
        /// call's duration is the whole batch's.
        /// </summary>
        public const string ApiBatchSize = "zabbix.api.batch.size";

        /// <summary>How a wire exchange is protected: <c>unencrypted</c>, <c>psk</c> or <c>cert</c>.</summary>
        public const string TlsMode = "zabbix.tls.mode";

        /// <summary>How a listener's connection was protected: <c>unencrypted</c>, <c>psk</c> or <c>cert</c>.</summary>
        public const string TlsAccept = "zabbix.tls.accept";

        /// <summary>Whether a redirect reset the target to the configured node, on <see cref="Instruments.WireRedirects"/>.</summary>
        public const string WireRedirectReset = "zabbix.wire.redirect.reset";

        /// <summary>Why a listener refused a connection, on <see cref="Instruments.ListenerRejectedConnections"/>.</summary>
        public const string ListenerRejection = "zabbix.listener.rejection";

        /// <summary>What a trapper did with values: <c>processed</c> or <c>failed</c>.</summary>
        public const string ListenerTrapperOutcome = "zabbix.listener.trapper.outcome";

        /// <summary>The store's name, as the application registered it.</summary>
        public const string StoreName = "zabbix.store.name";

        /// <summary>Why a store did not keep a record.</summary>
        public const string StoreReason = "zabbix.store.reason";

        /// <summary>The pull-plane operation: <c>history.page</c> or <c>watcher.tick</c>.</summary>
        public const string TreeOperation = "zabbix.tree.operation";

        /// <summary>A watched node's depth: <c>server</c>, <c>group</c>, <c>host</c> or <c>item</c>.</summary>
        public const string TreeScope = "zabbix.tree.scope";

        /// <summary>The value type a history page reads, as Zabbix numbers it.</summary>
        public const string TreeValueType = "zabbix.tree.value_type";

        /// <summary>A history page's limit.</summary>
        public const string TreeHistoryLimit = "zabbix.tree.history.limit";

        /// <summary>How many rows a history page returned.</summary>
        public const string TreeHistoryRows = "zabbix.tree.history.rows";

        /// <summary>The agent's name.</summary>
        public const string AgentName = "zabbix.agent.name";

        /// <summary>The request an agent's exchange carries: <c>active checks</c> or <c>agent data</c>.</summary>
        public const string AgentRequest = "zabbix.agent.request";

        /// <summary>What became of an agent's values: <c>delivered</c>, <c>failed</c> (acknowledged, and counted as failed in the server's answer), <c>rejected</c>, <c>retried</c>, <c>held</c>, <c>returned</c>, <c>abandoned</c>.</summary>
        public const string AgentDeliveryOutcome = "zabbix.agent.delivery.outcome";

        /// <summary>Why an agent dropped a meter's measurement: <c>series_limit</c> or <c>invalid_key</c>.</summary>
        public const string AgentMeterReason = "zabbix.agent.meter.reason";

        /// <summary>The proxy's name.</summary>
        public const string ProxyName = "zabbix.proxy.name";

        /// <summary>The proxy's exchange: <c>config</c>, <c>data</c> or <c>tasks</c>.</summary>
        public const string ProxyOperation = "zabbix.proxy.operation";

        /// <summary>Whether the proxy is <c>active</c> or <c>passive</c>.</summary>
        public const string ProxyMode = "zabbix.proxy.mode";

        /// <summary>What became of a proxy's records: <c>uploaded</c>, <c>held</c>, <c>refused</c>, <c>unmapped</c>, <c>invalid</c>.</summary>
        public const string ProxyOutcome = "zabbix.proxy.outcome";

        /// <summary>The <c>proxy data</c> kind a record travels as: <c>history</c>, <c>discovery</c>, <c>autoregistration</c>, <c>interface_availability</c>, <c>tasks</c>.</summary>
        public const string ProxyKind = "zabbix.proxy.kind";

        /// <summary>The configuration revision a proxy's exchange ended on, on the span only.</summary>
        public const string ProxyConfigRevision = "zabbix.proxy.config_revision";

        /// <summary>How many history values a proxy's page carried, on the span only.</summary>
        public const string ProxyPageValues = "zabbix.proxy.page.values";

        /// <summary>Whether the server has a proxy's uploads <c>enabled</c> or <c>disabled</c>.</summary>
        public const string ProxyUpload = "zabbix.proxy.upload";

        /// <summary>The PowerShell command's name.</summary>
        public const string PowerShellCommand = "zabbix.command";

        /// <summary>A PowerShell session's kind (<c>ActiveAgent</c>, <c>ActiveProxy</c>, <c>Watch</c>, and others).</summary>
        public const string PowerShellSessionKind = "zabbix.session.kind";

        /// <summary>A PowerShell session's name.</summary>
        public const string PowerShellSessionName = "zabbix.session.name";

        /// <summary>A PowerShell session's lifecycle phase: <c>start</c> or <c>stop</c>.</summary>
        public const string PowerShellSessionPhase = "zabbix.session.phase";

        /// <summary>A PowerShell handler's kind (<c>agent-item</c>, <c>discovery-tick</c>, and others).</summary>
        public const string PowerShellHandlerKind = "zabbix.handler.kind";

        /// <summary>A PowerShell handler invocation's outcome: <c>succeeded</c>, <c>failed</c> or <c>canceled</c>.</summary>
        public const string PowerShellHandlerOutcome = "zabbix.handler.outcome";
    }

    /// <summary>Provides the names of the events the SDK adds to its spans.</summary>
    public static class Events
    {
        /// <summary>A connect-time failover to the next node; each is also counted on <see cref="Instruments.WireFailovers"/>.</summary>
        public const string WireFailover = "zabbix.wire.failover";

        /// <summary>A followed redirect; each is also counted on <see cref="Instruments.WireRedirects"/>.</summary>
        public const string WireRedirect = "zabbix.wire.redirect";

        /// <summary>A frame the wire refused to read.</summary>
        public const string WireFrameRefused = "zabbix.wire.frame_refused";

        /// <summary>A wire exchange's deadline passed.</summary>
        public const string WireDeadline = "zabbix.wire.deadline";

        /// <summary>The API client renewed a session the server had ended, and sent the call again.</summary>
        public const string ApiSessionRenew = "zabbix.api.session.renew";
    }

    /// <summary>Provides the names of the SDK's spans that have a fixed name. A span named for its request or command has none here.</summary>
    public static class Spans
    {
        /// <summary>A framed request and its reply.</summary>
        public const string WireExchange = "zabbix.wire.exchange";

        /// <summary>A framed notification, written and never answered.</summary>
        public const string WireNotify = "zabbix.wire.notify";

        /// <summary>A listener's connection, one request each.</summary>
        public const string ListenerRequest = "zabbix.listener.request";

        /// <summary>One <c>history.get</c> page.</summary>
        public const string TreeHistoryPage = "zabbix.tree.history.page";

        /// <summary>One watcher tick.</summary>
        public const string TreeWatcherTick = "zabbix.tree.watcher.tick";

        /// <summary>One proxy configuration exchange.</summary>
        public const string ProxyConfig = "zabbix.proxy.config";

        /// <summary>One proxy history page.</summary>
        public const string ProxyData = "zabbix.proxy.data";

        /// <summary>One passive proxy's <c>proxy tasks</c> pull.</summary>
        public const string ProxyTasks = "zabbix.proxy.tasks";
    }
}
