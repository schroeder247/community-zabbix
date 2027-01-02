// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix.Proxy;

/// <summary>
/// Provides the active proxy's side of the server conversation (named apart from the generated
/// <c>ZabbixProxyClient</c>, which is the API's <c>proxy</c> object): pull the configuration (<c>proxy config</c>) and
/// merge it into the one held; push history (<c>proxy data</c>) with ids that rise through the session, and the
/// <c>proxy_delay</c> of what is left behind; probe a server that has disabled uploads. A façade over a
/// <see cref="ZabbixExchangeCallback"/> — one node or an HA list — with the session the server de-duplicates on and the protocol
/// version it compares.
/// </summary>
/// <remarks>
/// The version is derived, not a literal. It starts at the configured one; a configuration refusal that carries
/// the server's version (a major.minor mismatch always does, on 7.0 and 8.0) makes the uplink announce
/// the server's version from then on and ask once more. A refusal is a failure (<see cref="ZabbixProxyRefusedException"/>),
/// logged at Warning with the server's <c>info</c>, never an empty revision.
/// <para>The server drops a history row whose id is not above the last id it took in the session, and answers
/// <c>success</c> all the same, so the uplink sends a row with the id it was given only while that id rises above every id
/// the uplink has sent, and otherwise with the next one; a page sent again before the server took one keeps the ids it went
/// with, so the server still drops what it already has. Two uplinks given one session don't know each other's ids.</para>
/// </remarks>
public sealed class ZabbixProxyUplink
{
    /// <summary>
    /// Gets the protocol version an uplink announces when it's given none, until a server refuses it and names its own:
    /// 7.4.0, the same default as <see cref="ZabbixProxyOptions.Version"/>.
    /// </summary>
    public static Version DefaultVersion { get; } = ZabbixProxyProtocol.Default.ToVersion();

    /// <summary>
    /// Gets how long a <c>proxy config</c> exchange may take once its node is connected: upstream's 600 seconds
    /// (<c>proxyconfig.c</c>, <c>zbx_connect_to_server</c>), so a configuration of tens of megabytes isn't cut at the
    /// connection's <see cref="ZabbixConnectionOptions.Timeout"/> and asked for again for ever. The configuration exchange an
    /// uplink takes gets it from <see cref="ZabbixWireLink.AsExchange(ZabbixExchangeOptions, TimeSpan)"/>.
    /// </summary>
    public static TimeSpan ConfigurationTimeout { get; } = TimeSpan.FromSeconds(600);

    private readonly ZabbixExchangeCallback _exchange;
    private readonly ZabbixExchangeCallback _configExchange;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ZabbixProxyTelemetry _telemetry;
    private readonly string _component;
    private readonly Lock _versionGate = new();
    private readonly ZabbixProxyHistoryIds _ids = new();                                   // the session's history ids, rising
    private ZabbixComponentVersion _version;
    // Whether a refusing server's own version is taken (ZabbixProxyUplinkOptions.AdoptServerVersion); the hosted proxies' uplink always does.
    private readonly bool _adopts = true;

    /// <summary>
    /// An uplink for the proxy named <paramref name="proxyName"/> over <paramref name="exchange"/>: it announces
    /// <see cref="DefaultVersion"/> first, in a new session, on the system's clock, logs nowhere, and counts on the process's meter.
    /// </summary>
    /// <param name="exchange">What carries a request to the server and returns its reply, such as a link's <c>AsExchange()</c>.</param>
    /// <param name="proxyName">The proxy's name as the server knows it.</param>
    /// <exception cref="ArgumentException"><paramref name="proxyName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="exchange"/> or <paramref name="proxyName"/> is <see langword="null"/>.</exception>
    public ZabbixProxyUplink(ZabbixExchangeCallback exchange, string proxyName)
        : this(exchange, proxyName, options: null, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>
    /// An uplink for the proxy named <paramref name="proxyName"/> over <paramref name="exchange"/>, as <paramref name="options"/>
    /// says, with the application's logging, clock and meters.
    /// </summary>
    /// <param name="exchange">What carries a request to the server and returns its reply, such as a link's <c>AsExchange()</c>.</param>
    /// <param name="proxyName">The proxy's name as the server knows it.</param>
    /// <param name="options">The version to announce first and the session; the defaults when <see langword="null"/>.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock; the system's when <see langword="null"/>.</param>
    /// <param name="meters">The meter factory to count with; the process's meter when <see langword="null"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="proxyName"/> is empty, or the options' <see cref="ZabbixProxyUplinkOptions.Session"/> is not 32 characters.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="exchange"/> or <paramref name="proxyName"/> is <see langword="null"/>.</exception>
    public ZabbixProxyUplink(ZabbixExchangeCallback exchange, string proxyName, ZabbixProxyUplinkOptions? options, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(exchange, proxyName, options?.Version is { } version ? ZabbixComponentVersion.FromVersion(version) : null, time, loggers?.CreateLogger<ZabbixProxyUplink>(), options?.Session,
            meters is null ? null : new ZabbixProxyTelemetry(meters, time))

    {
        _adopts = options?.AdoptServerVersion ?? true;
    }

    /// <summary>
    /// An uplink for the proxy named <paramref name="proxyName"/> that pulls its configuration over
    /// <paramref name="configurationExchange"/> and sends the rest over <paramref name="exchange"/>, as
    /// <paramref name="options"/> says, with the application's logging, clock and meters. A configuration can be tens of
    /// megabytes, so its exchange takes a large reply and <see cref="ConfigurationTimeout"/> once connected, as
    /// <see cref="ZabbixActiveProxy"/> pulls it.
    /// </summary>
    /// <param name="exchange">What carries <c>proxy data</c> to the server and returns its reply, such as a link's <c>AsExchange(ZabbixExchangeOptions.AcceptLargeReplies)</c>.</param>
    /// <param name="proxyName">The proxy's name as the server knows it.</param>
    /// <param name="options">The version to announce first and the session; the defaults when <see langword="null"/>.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock; the system's when <see langword="null"/>.</param>
    /// <param name="meters">The meter factory to count with; the process's meter when <see langword="null"/>.</param>
    /// <param name="configurationExchange">What carries <c>proxy config</c> to the server and returns the configuration, such as the same link's
    /// <c>AsExchange(ZabbixExchangeOptions.AcceptLargeReplies, ZabbixProxyUplink.ConfigurationTimeout)</c>.</param>
    /// <exception cref="ArgumentException"><paramref name="proxyName"/> is empty, or the options' <see cref="ZabbixProxyUplinkOptions.Session"/> is not 32 characters.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="exchange"/>, <paramref name="proxyName"/> or <paramref name="configurationExchange"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// using var link = new ZabbixWireLink([new DnsEndPoint("zbx-server-01", 10051)]);
    /// var uplink = new ZabbixProxyUplink(
    ///     link.AsExchange(ZabbixExchangeOptions.AcceptLargeReplies),
    ///     "proxy-01",
    ///     options: null,
    ///     loggers,
    ///     time,
    ///     meters,
    ///     link.AsExchange(
    ///         ZabbixExchangeOptions.AcceptLargeReplies,
    ///         ZabbixProxyUplink.ConfigurationTimeout));
    /// </code>
    /// </example>
    public ZabbixProxyUplink(ZabbixExchangeCallback exchange, string proxyName, ZabbixProxyUplinkOptions? options, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters,
        ZabbixExchangeCallback configurationExchange)
        : this(exchange, proxyName, options?.Version is { } version ? ZabbixComponentVersion.FromVersion(version) : null, time, loggers?.CreateLogger<ZabbixProxyUplink>(), options?.Session,
            meters is null ? null : new ZabbixProxyTelemetry(meters, time), configurationExchange ?? throw new ArgumentNullException(nameof(configurationExchange)))

    {
        _adopts = options?.AdoptServerVersion ?? true;
    }

    // The active proxy's: `configExchange` carries proxy config alone, with the longer deadline upstream gives it, and
    // `component` is the hosted proxy's own name where the server knows it by another (ZabbixProxyOptions.HostName): the
    // requests carry `proxyName`, the logs and metrics say `component`, as the proxy's other parts do.
    internal ZabbixProxyUplink(ZabbixExchangeCallback exchange, string proxyName, ZabbixComponentVersion? version, TimeProvider? time, ILogger? logger, string? session, ZabbixProxyTelemetry? telemetry,
        ZabbixExchangeCallback? configExchange = null, string? component = null)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        ArgumentException.ThrowIfNullOrWhiteSpace(proxyName);
        // proxy.c zbx_get_proxy_protocol_version and the session check beside it: "invalid session token length %d" on
        // every request, so a session of another length is refused here, once, rather than by the server each time.
        if (session is not null && session.Length != ZabbixProxyUplinkOptions.SessionLength)
            throw new ArgumentException($"A proxy session is {ZabbixProxyUplinkOptions.SessionLength} characters, the only length the server accepts; this one is {session.Length}.", nameof(session));
        _exchange = exchange;
        _configExchange = configExchange ?? exchange;
        ProxyName = proxyName;
        _component = component ?? proxyName;
        _version = version ?? ZabbixProxyProtocol.Default;
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ZabbixProxyUplink>.Instance;
        _telemetry = telemetry ?? ZabbixProxyTelemetry.Shared;                                // never a meter of its own: an uplink is not disposed
        Session = session ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    }

    /// <summary>The proxy's name as the server knows it, which every request carries.</summary>
    public string ProxyName { get; }

    /// <summary>The session the server de-duplicates history on; new per process unless given, as the upstream proxy's token is.</summary>
    public string Session { get; }

    /// <summary>Gets the protocol version announced now: the one it was given, or the server's once a server refused it and named its own.</summary>
    public Version Version => ProtocolVersion.ToVersion();

    /// <summary>The protocol version announced now, as the protocol compares it.</summary>
    internal ZabbixComponentVersion ProtocolVersion
    {
        get { lock (_versionGate) return _version; }
    }

    /// <summary>
    /// Pulls the configuration: everything when <paramref name="held"/> is at revision 0, a delta otherwise; the reply is
    /// merged into <paramref name="held"/> (<see cref="ZabbixProxyConfiguration.Merge"/>).
    /// </summary>
    /// <param name="held">The configuration held.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The configuration after the reply; <paramref name="held"/> itself when nothing changed.</returns>
    /// <exception cref="ZabbixProxyRefusedException">The server refused (after adopting its version once, when it named one).</exception>
    public Task<ZabbixProxyConfiguration> GetConfigurationAsync(ZabbixProxyConfiguration held, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(held);
        return GetConfigurationCoreAsync(held, cancellationToken);
    }

    private async Task<ZabbixProxyConfiguration> GetConfigurationCoreAsync(ZabbixProxyConfiguration held, CancellationToken cancellationToken)
    {
        ZabbixOperation operation = _telemetry.StartConfig(_component, passive: false);
        try
        {
            ZabbixProxyConfiguration config = await PullAsync(held, adopt: true, cancellationToken).ConfigureAwait(false);
            _telemetry.Finish(operation, spanOnly: ZabbixProxyTelemetry.Revision(config.ConfigurationRevision));
            return config;
        }
        catch (Exception failure)
        {
            _telemetry.Finish(operation, failure);
            throw;
        }
    }

    /// <summary>What a <c>proxy config</c> the server closed without answering means, as the refusal's reason.</summary>
    /// <param name="proxyName">The proxy's name as the server knows it.</param>
    /// <returns>The reason, in the words event 7002 logs it with.</returns>
    internal static string NoAnswer(string proxyName)
        => $"the server closed the connection without answering; it does so when it does not know proxy '{proxyName}' "
            + "(not created yet, or not yet in its configuration cache: CacheUpdateFrequency) or does not allow its address or encryption; its log says which";

    private async Task<ZabbixProxyConfiguration> PullAsync(ZabbixProxyConfiguration held, bool adopt, CancellationToken cancellationToken)
    {
        ZabbixComponentVersion version = ProtocolVersion;
        string announced = version.ToString();
        var request = new ZabbixProxyConfigurationRequest("proxy config", ProxyName, announced, Session, held.ConfigurationRevision, held.HostmapRevision is 0 ? null : held.HostmapRevision);
        ReadOnlyMemory<byte> reply;
        try
        {
            reply = await _configExchange(JsonSerializer.SerializeToUtf8Bytes(request, ZabbixProxyJson.Default.ZabbixProxyConfigurationRequest), cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException silent) when (ZabbixHeader.IsNoReply(silent))
        {
            // The server logs why and sends nothing (zbx_send_proxyconfig); say what that means from here.
            string reason = NoAnswer(ProxyName);
            ProxyLog.ProxyConfigRefused(_logger, _component, announced, "unknown", reason);
            throw new ZabbixProxyRefusedException($"The server refused proxy config: {reason}.", silent);
        }
        using JsonDocument document = JsonDocument.Parse(reply);
        JsonElement root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("response", out JsonElement response) && TextOf(response) != "success")
        {
            string? info = root.TryGetProperty("info", out JsonElement text) ? TextOf(text) : null;
            string? serverVersion = root.TryGetProperty("version", out JsonElement named) ? TextOf(named) : null;
            string reason = info ?? "no reason given";
            ProxyLog.ProxyConfigRefused(_logger, _component, announced, serverVersion ?? "unknown", reason);
            if (adopt && _adopts && ZabbixComponentVersion.TryParse(serverVersion, CultureInfo.InvariantCulture, out ZabbixComponentVersion server) && !ZabbixProxyProtocol.ServesConfig(server, version))
            {
                lock (_versionGate) _version = server;
                string adopted = server.ToString();
                ProxyLog.ProxyVersionAdopted(_logger, _component, adopted, announced, serverVersion);
                return await PullAsync(held, adopt: false, cancellationToken).ConfigureAwait(false);
            }
            throw ZabbixProxyRefusedException.ForRequest("proxy config", info,
                ZabbixComponentVersion.TryParse(serverVersion, CultureInfo.InvariantCulture, out ZabbixComponentVersion parsed) ? parsed.ToVersion() : null);
        }
        ZabbixProxyConfiguration merged = held.MergeAt(root, _time);
        bool fullSync = ZabbixProxyConfiguration.IsFullSync(root);
        if (!ReferenceEquals(merged, held))
            ProxyLog.ProxyConfigReceived(_logger, _component, merged.ConfigurationRevision, fullSync, merged.Hosts.Count, merged.Items.Count);
        return merged;
    }

    // A member the protocol says is a string, read whatever the server put there: a refusal whose response, info or
    // version is a number or an object is still a refusal, never a defect that stops the configuration loop.
    private static string? TextOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => value.GetRawText(),
    };

    /// <summary>
    /// Pushes one page — history, discovery, auto-registration, interface availability, task results; the server's answer
    /// says whether it took it and whether uploads are on. A history row goes with its <see cref="ZabbixProxyHistoryItem.Sequence"/>
    /// while that rises above every id this uplink has sent, and with the next id otherwise, so the server never drops it as
    /// one it already has; a page sent again before the server took one goes with the ids it went with.
    /// </summary>
    /// <param name="page">The page: whichever of its lists aren't empty.</param>
    /// <param name="backlog">Whether more is held behind this page (upstream's <c>more</c>), so the server expects the next one at once.</param>
    /// <param name="proxyDelay">How long the oldest value left behind has waited (upstream's <c>proxy_delay</c>), in whole seconds; omitted when under one.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The server's answer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="proxyDelay"/> is negative.</exception>
    /// <exception cref="JsonException">The server's reply isn't an answer to <c>proxy data</c>.</exception>
    /// <example>
    /// <code language="csharp">
    /// ZabbixProxyResponse answer = await uplink.UploadAsync(
    ///     page,
    ///     ZabbixProxyBacklog.More,
    ///     TimeSpan.FromSeconds(30));
    /// </code>
    /// </example>
    public Task<ZabbixProxyResponse> UploadAsync(ZabbixProxyDataPage page, ZabbixProxyBacklog backlog, TimeSpan proxyDelay, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentOutOfRangeException.ThrowIfLessThan(proxyDelay, TimeSpan.Zero);
        return SendAsync(page, backlog == ZabbixProxyBacklog.More, (long)proxyDelay.TotalSeconds, cancellationToken);
    }

    /// <summary>Asks a server that has disabled uploads whether it has enabled them: a <c>proxy data</c> with every list empty.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The server's answer.</returns>
    /// <exception cref="JsonException">The server's reply isn't an answer to <c>proxy data</c>.</exception>
    public Task<ZabbixProxyResponse> ProbeAsync(CancellationToken cancellationToken = default) => SendAsync(ZabbixProxyDataPage.Empty, more: false, proxyDelay: 0, cancellationToken);

    private async Task<ZabbixProxyResponse> ExchangeDataAsync(ZabbixProxyDataRequest request, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> reply = await _exchange(JsonSerializer.SerializeToUtf8Bytes(request, ZabbixProxyJson.Default.ZabbixProxyDataRequest), cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(reply.Span, ZabbixProxyJson.Default.ZabbixProxyResponse)
            ?? throw new JsonException("The server answered proxy data with null.");
    }

    // Asks for the configuration at the version announced, only to hear the server's: a server that does not serve that
    // version refuses and names its own (zbx_send_proxyconfig), which the uplink then announces. False when the server
    // named none, served the request, or could not be asked: the refusal of the data stands.
    private async Task<bool> TryAdoptServerVersionAsync(CancellationToken cancellationToken)
    {
        ZabbixComponentVersion version = ProtocolVersion;
        string announced = version.ToString();
        var request = new ZabbixProxyConfigurationRequest("proxy config", ProxyName, announced, Session, ConfigurationRevision: long.MaxValue, HostmapRevision: null);
        try
        {
            ReadOnlyMemory<byte> reply = await _configExchange(JsonSerializer.SerializeToUtf8Bytes(request, ZabbixProxyJson.Default.ZabbixProxyConfigurationRequest), cancellationToken).ConfigureAwait(false);
            using JsonDocument document = JsonDocument.Parse(reply);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("response", out JsonElement response) || TextOf(response) == "success") return false;
            string? serverVersion = root.TryGetProperty("version", out JsonElement named) ? TextOf(named) : null;
            if (!ZabbixComponentVersion.TryParse(serverVersion, CultureInfo.InvariantCulture, out ZabbixComponentVersion server) || ZabbixProxyProtocol.ServesConfig(server, version)) return false;
            lock (_versionGate) _version = server;
            string adopted = server.ToString();
            ProxyLog.ProxyVersionAdopted(_logger, _component, adopted, announced, serverVersion);
            return true;
        }
        catch (Exception failure) when (failure is InvalidDataException or JsonException or IOException or System.Net.Sockets.SocketException or TimeoutException)
        {
            return false;
        }
    }

    /// <summary>The upload in the protocol's own terms, for the proxies' send turn.</summary>
    internal async Task<ZabbixProxyResponse> SendAsync(ZabbixProxyDataPage page, bool more, long proxyDelay, CancellationToken cancellationToken)
    {
        ZabbixOperation operation = _telemetry.StartData(_component, passive: false);
        try
        {
            DateTimeOffset now = _time.GetUtcNow();
            IReadOnlyList<ZabbixProxyHistoryItem>? history = page.History is { Count: > 0 } h ? _ids.Assign(h) : null;
            var request = new ZabbixProxyDataRequest("proxy data", ProxyName, Session, history,
                page.Discovery is { Count: > 0 } discovery ? discovery : null,
                page.Autoregistration is { Count: > 0 } autoreg ? autoreg : null,
                page.Availability is { Count: > 0 } availability ? availability : null,
                page.Tasks is { Count: > 0 } tasks ? tasks : null,
                more ? ZabbixProxyBacklog.More : ZabbixProxyBacklog.None, Version, now, proxyDelay > 0 ? TimeSpan.FromSeconds(proxyDelay) : null)
            {
                HostAvailability = page.HostAvailability is { Count: > 0 } hosts ? hosts : null,
            };
            ZabbixProxyResponse response = await ExchangeDataAsync(request, cancellationToken).ConfigureAwait(false);
            // A server refuses the data of a proxy whose version it does not support, and does not say its own
            // (recv_proxy_data). A proxy config request is the one it answers with its version, so the uplink asks once,
            // adopts it and sends the page again, with the ids it went with.
            if (response.IsVersionNotSupported && _adopts && await TryAdoptServerVersionAsync(cancellationToken).ConfigureAwait(false))
                response = await ExchangeDataAsync(request with { Version = Version }, cancellationToken).ConfigureAwait(false);
            if (history is not null && response.IsSuccess) _ids.Taken();
            if (_logger.IsEnabled(LogLevel.Debug))
                ProxyLog.ProxyDataSent(_logger, _component, history?.Count ?? 0, history is [.., var last] ? last.Sequence : 0, more, response.Response ?? "none", response.UploadDisabled ? "disabled" : "enabled");
            _telemetry.Finish(operation, errorType: response.IsSuccess ? null : "refused",
                extra: new TagList { { "zabbix.proxy.upload", response.UploadDisabled ? "disabled" : "enabled" } }, spanOnly: ZabbixProxyTelemetry.PageValues(history?.Count ?? 0));
            return response;
        }
        catch (Exception failure)
        {
            _telemetry.Finish(operation, failure);
            throw;
        }
    }
}
