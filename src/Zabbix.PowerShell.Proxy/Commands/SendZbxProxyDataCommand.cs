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
/// <para type="synopsis">Pushes one page of proxy data as an active proxy, with no session.</para>
/// <para type="description">One <c>proxy data</c>
/// exchange with the server, as the proxy named <c>-ProxyName</c>: history values (<c>-History</c>, from
/// <c>New-ZbxProxyHistoryItem</c>), or a whole page (<c>-ProxyData</c>, from <c>New-ZbxProxyData</c>) with network discovery,
/// auto-registration, interface availability and task results beside them. Piped values and pages are one page, sent at
/// the end. A server that requires TLS from the proxy (its <c>tls_accept</c>) is reached with <c>-Psk</c> (the identity
/// is the proxy's name unless <c>-PskIdentity</c> says otherwise), or the certificate parameters, as the proxy's own
/// <c>TLSConnect</c> would.</para>
/// <para type="description">
/// A server takes data only from a proxy of a version it supports. Without <c>-Version</c> the command announces the
/// newest it knows and, when the server refuses that, asks the server for its own version and sends the page again
/// under it, as <c>Start-ZbxActiveProxy</c> adapts. With <c>-Version</c> the command announces that version and no
/// other. A server that refuses the data for the version is a warning that says what to do.
/// </para>
/// </summary>
[Cmdlet(VerbsCommunications.Send, "ZbxProxyData", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low, DefaultParameterSetName = ParameterSets.History)]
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

    /// <summary>The history values to push (<c>New-ZbxProxyHistoryItem</c>).</summary>
    [Parameter(Mandatory = true, Position = 2, ValueFromPipeline = true, ParameterSetName = ParameterSets.History)]
    public ZabbixProxyHistoryItem[] History { get; set; } = null!;

    /// <summary>
    /// The page to push (<c>New-ZbxProxyData</c>): history, network discovery, auto-registration, interface availability
    /// and task results. Several are sent as one.
    /// </summary>
    [Parameter(Mandatory = true, Position = 2, ValueFromPipeline = true, ParameterSetName = ParameterSets.Page)]
    [ValidateNotNull]
    public ZabbixProxyDataPage[] ProxyData { get; set; } = null!;

    /// <summary>Whether more is held behind this page.</summary>
    [Parameter]
    public SwitchParameter More { get; set; }

    /// <summary>
    /// How old the oldest value left behind is: Zabbix's time suffix (<c>'5m'</c>), seconds or a time span; nothing is
    /// left behind when omitted, as with zero.
    /// </summary>
    [Parameter]
    [ZabbixDuration(RecordField = true)]
    public TimeSpan? ProxyDelay { get; set; }

    /// <summary>
    /// The proxy version to announce (<c>7.0</c>). When omitted, the newest the module knows, and the server's own once
    /// the server refuses that: a server takes data from a proxy of its own major version, no newer than itself.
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

    private protected override string? DefaultPskIdentity => ProxyName;

    private readonly List<PSObject> _gathered = [];

    /// <inheritdoc/>
    /// <remarks>Gathers: piped values and pages are one page, sent at the end, not one upload and connection per record.</remarks>
    private protected override void ProcessInput()
    {
        if (ParameterSetName == ParameterSets.Page) _gathered.AddRange(ProxyData.Select(PSObject.AsPSObject));
        else _gathered.AddRange(History.Select(PSObject.AsPSObject));
    }

    /// <inheritdoc/>
    private protected override void FinishInput()
    {
        if (ZabbixProxyScripts.ToPage(_gathered, out _) is not { } page) return;
        IReadOnlyList<DnsEndPoint> nodes = Server;
        TimeProvider time = ZabbixContext.Time;
        var options = new ZabbixConnectionOptions { Tls = TlsOptions };
        // It writes values into the server's history, like Send-ZbxData/-History (ConfirmImpact Low).
        if (!ShouldProcess($"{Describe(page)} as proxy {ProxyName}", "Send proxy data")) return;
        Progress.Select(ZabbixProxyScripts.ItemCount(page));
        ZabbixProxyBacklog backlog = More ? ZabbixProxyBacklog.More : ZabbixProxyBacklog.None;
        TimeSpan delay = ProxyDelay ?? TimeSpan.Zero;
        Version? announced = null;
        // -Version is the caller's word for what to announce: the command adapts to the server only without it.
        Version? asked = Version;
        // No connection: a retry is logged to this command's own streams (-Verbose).
        using var loggers = new ZabbixCommandLoggers(time);
        if (TryRun(async cancellationToken =>
            {
                // The connection lives for the upload and its retries: disposing it releases what certificate mode read. One
                // uplink, so a retry is the same session with the same ids, which the server drops when it has them.
                using ZabbixWireLink link = ZabbixWireLinks.Open(nodes, options, time, loggers: null);
                var uplink = new ZabbixProxyUplink(link.AsExchange(), ProxyName, new ZabbixProxyUplinkOptions { Version = Version, AdoptServerVersion = asked is null }, loggers.Factory, time, meters: null);
                ZabbixProxyResponse answer = await ZabbixRetryParameters.RunAsync(this, "Send-ZbxProxyData", time, loggers.Factory,
                    token => uplink.UploadAsync(page, backlog, delay, token), cancellationToken).ConfigureAwait(false);
                announced = uplink.Version;
                return answer;
            }, out ZabbixProxyResponse? response, ProxyName))
        {
            // The server does not say its own version when it refuses the data for the proxy's, and the uplink has
            // already asked for it: say what the script can do, loudly, since "failed" alone reads as bad data.
            if (response.IsVersionNotSupported)
            {
                WriteWarning(asked is not null
                    ? $"The server refused the data because it does not support proxy version {announced?.ToString(2) ?? asked.ToString()}, which -Version asked for: "
                        + "leave -Version out and the command asks the server for its version, or pass the server's major.minor (Get-ZbxApiInfo on a connection to it says which)."
                    : $"The server refused the data because it does not support proxy version {announced?.ToString(2) ?? "(unknown)"} and did not name its own: "
                        + "pass -Version with the server's major.minor (Get-ZbxApiInfo on a connection to it says which).");
            }
            WriteResult(response);
        }
    }

    // What the page carries, for the confirmation: "3 value(s)", then the other kinds it has.
    private static string Describe(ZabbixProxyDataPage page)
    {
        List<string> parts = [$"{page.History?.Count ?? 0} value(s)"];
        if (page.Discovery is { Count: > 0 } discovery) parts.Add($"{discovery.Count} discovery result(s)");
        if (page.Autoregistration is { Count: > 0 } autoregistration) parts.Add($"{autoregistration.Count} auto-registration(s)");
        if (page.Availability is { Count: > 0 } availability) parts.Add($"{availability.Count} interface availability item(s)");
        if (page.Tasks is { Count: > 0 } tasks) parts.Add($"{tasks.Count} task result(s)");
        return string.Join(", ", parts);
    }

    private static class ParameterSets
    {
        public const string History = "History";
        public const string Page = "Page";
    }
}
