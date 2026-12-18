// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.Protocol;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Pushes one page of history as an active proxy, with no session.</para>
/// <para type="description">One <c>proxy data</c>
/// exchange with the server, as the proxy named <c>-ProxyName</c>. A server that requires TLS from the proxy (its
/// <c>tls_accept</c>) is reached with <c>-PskIdentity</c> and <c>-Psk</c>, or the certificate parameters, as the proxy's
/// own <c>TLSConnect</c> would.</para>
/// </summary>
[Cmdlet(VerbsCommunications.Send, "ZbxProxyData", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
[OutputType(typeof(ZabbixProxyResponse))]
public sealed class SendZbxProxyDataCommand : ZabbixWireCmdlet, IZabbixRetryParameters
{
    /// <summary>The proxy's name as the server knows it.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNullOrWhiteSpace]
    public string ProxyName { get; set; } = null!;

    /// <summary>
    /// The server: <c>host</c> or <c>host:port</c> (port 10051 when omitted; an IPv6 address with a port is bracketed,
    /// <c>[::1]:10051</c>). Several are the nodes of one HA cluster, tried in order.
    /// </summary>
    [Parameter(Mandatory = true, Position = 1)]
    [ValidateNotNullOrEmpty]
    [ZabbixEndPoint]
    public DnsEndPoint[] Server { get; set; } = null!;

    /// <summary>The values to push.</summary>
    [Parameter(Mandatory = true, Position = 2, ValueFromPipeline = true)]
    public ZabbixProxyHistoryItem[] History { get; set; } = null!;

    /// <summary>Whether more is held behind this page.</summary>
    [Parameter]
    public SwitchParameter More { get; set; }

    /// <summary>How old, in seconds, the oldest value left behind is; 0 when nothing is left.</summary>
    [Parameter]
    [ValidateRange(0, long.MaxValue)]
    public long ProxyDelay { get; set; }

    /// <summary>
    /// The proxy version to announce (<c>7.0.0</c>); 7.4 when omitted. A server refuses a proxy newer than itself ("current
    /// proxy version is not supported by server"), as a 7.0 server does with the 7.4 default.
    /// </summary>
    [Parameter]
    public Version? Version { get; set; }

    /// <summary>
    /// How many times the page is sent again after it failed, as <c>Invoke-RestMethod -MaximumRetryCount</c> retries; none
    /// when omitted, so a failure is reported at once. A retry is the same upload, whose values the server drops when it has
    /// them, so it goes again whatever failed: the connection, the exchange or the deadline; a server that refused the
    /// request or the TLS handshake is reported at once.
    /// </summary>
    [Parameter]
    [ValidateRange(0, int.MaxValue)]
    public int MaximumRetryCount { get; set; }

    /// <summary>
    /// How long, in seconds, a retry waits after the failed try, as <c>Invoke-RestMethod -RetryIntervalSec</c> waits: 5 when
    /// omitted, the same before every retry.
    /// </summary>
    [Parameter]
    [ValidateRange(1, ZabbixRetryParameters.LongestIntervalSec)]
    public int RetryIntervalSec { get; set; } = ZabbixRetryParameters.DefaultIntervalSec;

    private readonly List<ZabbixProxyHistoryItem> _history = [];

    /// <inheritdoc/>
    /// <remarks>Gathers: piped values are one page, sent at the end, not one upload and connection per record.</remarks>
    protected override void ProcessRecord() => _history.AddRange(History);

    /// <inheritdoc/>
    protected override void EndProcessing()
    {
        if (_history.Count == 0) return;
        IReadOnlyList<DnsEndPoint> nodes = Server;
        TimeProvider time = ZabbixContext.Time;
        var options = new ZabbixConnectionOptions { Tls = TlsOptions };
        ZabbixProxyHistoryItem[] history = [.. _history];
        // It writes values into the server's history, like Send-ZbxData/-History (ConfirmImpact Low).
        if (!ShouldProcess($"{history.Length} value(s) as proxy {ProxyName}", "Send proxy data")) return;
        ZabbixProxyBacklog backlog = More ? ZabbixProxyBacklog.More : ZabbixProxyBacklog.None;
        TimeSpan delay = TimeSpan.FromSeconds(ProxyDelay);
        // No connection: a retry is logged to this command's own streams (-Verbose).
        using var loggers = new ZabbixCommandLoggers(time);
        if (TryRun(async cancellationToken =>
            {
                // The connection lives for the upload and its retries: disposing it releases what certificate mode read. One
                // uplink, so a retry is the same session with the same ids, which the server drops when it has them.
                using ZabbixWireLink link = ZabbixWireLinks.Open(nodes, options, time, loggers: null);
                var uplink = new ZabbixProxyUplink(link.AsExchange(), ProxyName, new ZabbixProxyUplinkOptions { Version = Version }, loggers: null, time, meters: null);
                var page = new ZabbixProxyDataPage { History = history };
                return await ZabbixRetryParameters.RunAsync(this, "Send-ZbxProxyData", time, loggers.Factory,
                    token => uplink.UploadAsync(page, backlog, delay, token), cancellationToken).ConfigureAwait(false);
            }, out ZabbixProxyResponse? response, ProxyName))
        {
            WriteObject(response);
        }
    }
}
