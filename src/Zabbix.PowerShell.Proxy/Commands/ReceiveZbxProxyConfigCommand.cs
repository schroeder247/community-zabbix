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
/// <para type="synopsis">Pulls an active proxy's configuration once, with no session.</para>
/// <para type="description">One <c>proxy config</c>
/// exchange with the server, as the proxy named <c>-ProxyName</c>; nothing keeps running (<c>Start-ZbxActiveProxy</c> is
/// the session that pulls on a cadence). Pipe the result back in as <c>-Held</c> for a delta pull (a revision of 0 asks
/// for everything). A server that requires TLS from the proxy is reached with <c>-PskIdentity</c> and <c>-Psk</c>, or
/// the certificate parameters.</para>
/// </summary>
[Cmdlet(VerbsCommunications.Receive, "ZbxProxyConfig")]
[OutputType(typeof(ZabbixProxyConfiguration))]
public sealed class ReceiveZbxProxyConfigCommand : ZabbixWireCmdlet, IZabbixRetryParameters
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

    /// <summary>The configuration already held (a prior pull's result); everything is asked for when omitted.</summary>
    [Parameter(ValueFromPipeline = true)]
    public ZabbixProxyConfiguration? Held { get; set; }

    /// <summary>
    /// How many times the pull is sent again after it failed, as <c>Invoke-RestMethod -MaximumRetryCount</c> retries; none
    /// when omitted, so a failure is reported at once. A configuration is a read, so it goes again whatever failed: the
    /// connection, the exchange or the deadline; a server that refused the request or the TLS handshake is reported at once.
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

    private protected override string? DefaultPskIdentity => ProxyName;

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        IReadOnlyList<DnsEndPoint> nodes = Server;
        TimeProvider time = ZabbixContext.Time;
        var options = new ZabbixConnectionOptions { Tls = TlsOptions };
        ZabbixProxyConfiguration held = Held ?? ZabbixProxyConfiguration.Empty;
        // No connection: a retry is logged to this command's own streams (-Verbose).
        using var loggers = new ZabbixCommandLoggers(time);
        if (TryRun(async cancellationToken =>
            {
                // The connection lives for the pull and its retries: disposing it releases what certificate mode read. Large
                // replies: upstream's proxy receives its configuration as a large frame (zbx_tcp_recv_large), in up to 600
                // seconds once connected (proxyconfig.c), so a large one isn't cut at the connection's timeout.
                using ZabbixWireLink link = ZabbixWireLinks.Open(nodes, options, time, loggers: null);
                var uplink = new ZabbixProxyUplink(link.AsExchange(ZabbixExchangeOptions.AcceptLargeReplies), ProxyName, options: null, loggers: null, time, meters: null,
                    link.AsExchange(ZabbixExchangeOptions.AcceptLargeReplies, ZabbixProxyUplink.ConfigurationTimeout));
                return await ZabbixRetryParameters.RunAsync(this, "Receive-ZbxProxyConfig", time, loggers.Factory,
                    token => uplink.GetConfigurationAsync(held, token), cancellationToken).ConfigureAwait(false);
            }, out ZabbixProxyConfiguration? config, ProxyName))
        {
            WriteResult(config);
        }
    }
}
