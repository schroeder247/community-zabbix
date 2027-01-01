// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Community.Zabbix.Diagnostics;

namespace Community.Zabbix.Protocol;

/// <summary>
/// Provides the framed-TCP wire's traces and metrics, under <see cref="ZabbixTelemetryNames.Wire"/>: a
/// client span per exchange or notification carrying <c>server.address</c>, <c>server.port</c>,
/// <c>network.transport</c> = <c>tcp</c>, <c>zabbix.tls.mode</c> and the request it carries (<c>rpc.method</c>); the duration histogram
/// <see cref="DurationInstrument"/> in seconds with the same tags and <c>error.type</c> on failure; a client span per
/// server-wire request named for the request (<c>rpc.method</c>), its duration on the same histogram; and counters for
/// the events a dashboard counts: failovers and redirects.
/// </summary>
internal sealed class ZabbixWireTelemetry : ZabbixLayerTelemetry
{
    /// <summary>The span of a request/reply exchange.</summary>
    public const string ExchangeSpan = ZabbixTelemetryNames.Spans.WireExchange;

    /// <summary>The span of a notification (written, never answered).</summary>
    public const string NotifySpan = ZabbixTelemetryNames.Spans.WireNotify;

    /// <summary>The duration histogram, seconds, per exchange or notification.</summary>
    public const string DurationInstrument = ZabbixTelemetryNames.Instruments.WireExchangeDuration;

    /// <summary>The counter of connect-time failovers from one node to the next.</summary>
    public const string FailoverInstrument = ZabbixTelemetryNames.Instruments.WireFailovers;

    /// <summary>The counter of redirect replies (a proxy group moving a host).</summary>
    public const string RedirectInstrument = ZabbixTelemetryNames.Instruments.WireRedirects;

    /// <summary>The span event for a failover.</summary>
    public const string FailoverEvent = ZabbixTelemetryNames.Events.WireFailover;

    /// <summary>The span event for a refused frame.</summary>
    public const string FrameRefusedEvent = ZabbixTelemetryNames.Events.WireFrameRefused;

    /// <summary>The span event for a followed redirect (a new target, or a reset).</summary>
    public const string RedirectEvent = ZabbixTelemetryNames.Events.WireRedirect;

    /// <summary>The span event for a passed deadline.</summary>
    public const string DeadlineEvent = ZabbixTelemetryNames.Events.WireDeadline;

    /// <summary>The wire's <c>rpc.system.name</c>, and the name of a server-wire request's span when the request is <c>_OTHER</c>.</summary>
    public const string SystemName = "zabbix";

    private static readonly ActivitySource s_activities = new(ZabbixTelemetryNames.Wire, ScopeVersion(typeof(ZabbixWireTelemetry).Assembly));
    private static readonly Lazy<ZabbixWireTelemetry> s_fallback = new(() => new ZabbixWireTelemetry(null, null));
    private readonly Counter<long> _failovers;
    private readonly Counter<long> _redirects;

    /// <summary>The wire's telemetry on the host's meter factory.</summary>
    /// <param name="meters">The host's meter factory; <see langword="null"/> to own the meter.</param>
    /// <param name="time">The clock durations are measured on.</param>
    public ZabbixWireTelemetry(IMeterFactory? meters, TimeProvider? time = null)
        : base(s_activities, ZabbixTelemetryNames.Wire, DurationInstrument, "How long one framed exchange took, connect to reply.", meters, time)
    {
        _failovers = Meter.CreateCounter<long>(FailoverInstrument, unit: "{failover}", description: "Connect-time failovers from one node to the next.");
        _redirects = Meter.CreateCounter<long>(RedirectInstrument, unit: "{redirect}", description: "Replies that redirected the request to another node.");
    }

    /// <summary>
    /// The instance an exchange built without a container reports to: one per process, owning one
    /// <see cref="ZabbixTelemetryNames.Wire"/> meter, because an exchange is a delegate with no lifetime to dispose a meter
    /// of its own at (a meter per delegate would stay registered for the life of the process). A registration never reaches
    /// it: <c>AddZabbixWireClient</c> registers the container's meter factory with the client.
    /// </summary>
    internal static ZabbixWireTelemetry Shared => s_fallback.Value;

    internal ZabbixOperation StartExchange(bool notify, ZabbixTlsConnectMode tls, ReadOnlySpan<byte> request)
        => Start(notify ? NotifySpan : ExchangeSpan, ActivityKind.Client, new TagList
        {
            { "network.transport", "tcp" },
            { ZabbixTelemetryNames.Tags.TlsMode, TlsModeTag(tls) },
            { ZabbixRpcConventions.SystemName, SystemName },
            { ZabbixRpcConventions.Method, ZabbixRequestName.Of(request) },
        });

    /// <summary>
    /// Opens a server-wire request: the span is named for the request, as an RPC span is for its method. It names no node:
    /// a failover can move the request to another, so the exchange beneath it names the node that answered or failed. A
    /// request the protocol doesn't know is <c>_OTHER</c> on the span and the duration, and the span is named
    /// <c>zabbix</c> and carries the caller's text as <c>rpc.method_original</c>, as the RPC conventions ask and as the
    /// API client does: a caller's text (a typo, a made-up request) would otherwise be a series for the life of the process.
    /// </summary>
    /// <param name="request">The request (<c>queue.get</c>, <c>status.get</c>, …), as the caller wrote it.</param>
    /// <returns>The operation.</returns>
    internal ZabbixOperation StartServerWireRequest(string request)
    {
        string method = ZabbixRequestName.Of(request);
        bool known = method != ZabbixRequestName.OtherRequest;
        TagList spanOnly = known ? default : new TagList { { ZabbixRpcConventions.MethodOriginal, request } };
        return Start(known ? method : SystemName, ActivityKind.Client, new TagList { { ZabbixRpcConventions.SystemName, SystemName }, { ZabbixRpcConventions.Method, method } }, spanOnly);
    }

    internal static TagList Peer(ZabbixServerNode node) => new() { { "server.address", node.Host }, { "server.port", node.Port } };

    internal void Failover(in ZabbixOperation operation, ZabbixServerNode node, string errorType)
    {
        TagList tags = Peer(node);
        tags.Add("error.type", errorType);
        _failovers.Add(1, tags);
        Event(operation, FailoverEvent, tags);
    }

    internal void Redirected(in ZabbixOperation operation, ZabbixServerNode node, bool reset)
    {
        TagList tags = Peer(node);
        tags.Add(ZabbixTelemetryNames.Tags.WireRedirectReset, reset);
        _redirects.Add(1, tags);
        Event(operation, RedirectEvent, tags);
    }

    private static string TlsModeTag(ZabbixTlsConnectMode tls) => tls switch
    {
        ZabbixTlsConnectMode.Certificate => "cert",
        ZabbixTlsConnectMode.Psk => "psk",
        _ => "unencrypted",
    };
}
