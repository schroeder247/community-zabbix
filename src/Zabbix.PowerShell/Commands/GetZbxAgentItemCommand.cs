// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.Protocol;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Queries an item value straight from a Zabbix agent (the <c>zabbix_get</c> protocol) — no server, no connection needed.</para>
/// <para type="description">An agent that accepts only TLS (its <c>TLSAccept</c>) is asked over TLS as <c>zabbix_get</c>
/// asks it: <c>-PskIdentity</c> and <c>-Psk</c>, or <c>-Certificate</c>, <c>-CertificateKey</c> and
/// <c>-CertificateAuthority</c>, with <c>-Tls</c> to choose when both are given.</para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxAgentItem")]
[OutputType(typeof(ZabbixAgentAnswer))]
public sealed class GetZbxAgentItemCommand : ZabbixWireCmdlet, IZabbixRetryParameters
{
    /// <summary>
    /// The agent: <c>host</c> or <c>host:port</c> (port 10050 when omitted; an IPv6 address with a port is bracketed,
    /// <c>[::1]:10050</c>).
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    [Alias("ComputerName")]
    [ZabbixEndPoint(ZabbixWireClient.DefaultAgentPort)]
    public DnsEndPoint? Agent { get; set; }

    /// <summary>The item key(s) to query.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    [ValidateNotNullOrEmpty]
    [ZabbixValue<ZabbixItemKey>(Required = true)]
    public ZabbixItemKey[]? Key { get; set; }

    /// <summary>The connect/read timeout, 1 to 300 seconds; 10 seconds by default. Takes Zabbix's time suffix (<c>'30s'</c>, <c>'5m'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration(MinimumSeconds = 1, MaximumSeconds = 300)]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How many times a key is asked again after the agent could not answer, as <c>Invoke-RestMethod -MaximumRetryCount</c>
    /// retries; none when omitted, so a failure is reported at once. A read changes nothing, so it goes again whatever failed:
    /// the connection, the exchange or the deadline. A <c>system.run</c> key runs a command on the agent, so it goes again only
    /// when the agent cannot have received it: the connection failed, or the agent broke off the TLS handshake. An agent that
    /// refused the TLS handshake, or answered that it can't read the key, is reported at once.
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

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        DnsEndPoint node = Agent!;
        var connection = new ZabbixConnectionOptions { Timeout = Timeout, Tls = TlsOptions };
        // No connection: the client logs to this command's own streams.
        using var loggers = new ZabbixCommandLoggers(ZabbixContext.Time);
        TimeProvider time = ZabbixContext.Time;
        // Opened through the bridge: TLS words that do not validate, or certificate files that cannot be read, are this
        // record's error, as a failed exchange is. The connection lives for this record's keys: disposing it releases
        // what certificate mode read.
        if (!TryRun(_ => Task.FromResult(ZabbixWireLinks.Open([node], connection, time, loggers.Factory)), out ZabbixWireLink? link, node)) return;
        using ZabbixWireLink owned = link;
        using var wire = new ZabbixWireClient(owned.AsExchange(), new ZabbixWireClientOptions { Resilience = ZabbixRetryParameters.Wire(this) }, loggers.Factory, time, meters: null);
        foreach (string key in Visit(Key!.Select(key => key.ToString())))
        {
            if (TryRun(cancellationToken => wire.GetAgentItemAsync(ZabbixEndPoint.Format(node), key, cancellationToken), out ZabbixAgentAnswer? answer, key))
                WriteResult(answer);
        }
    }
}
