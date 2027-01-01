// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;
using Community.Zabbix.PowerShell.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Sends values to a server or proxy's trapper (the sender protocol, <c>zabbix_sender</c>'s).</para>
/// <para type="description">
/// One value from <c>-HostName</c>/<c>-Key</c>/<c>-Value</c>, or a batch piped by property name (any object with
/// <c>Host</c>/<c>Key</c>/<c>Value</c> — and optionally <c>Clock</c>/<c>Ns</c> — properties, one send per pipeline
/// record collected into one request). The trapper is <c>-Server</c>, else the connection's own
/// (<c>Connect-ZbxServer -Trapper</c>), else the API's active HA node, exactly as the other protocol commands resolve it.
/// With <c>-Server</c> no connection is needed: the sender protocol carries no credentials, as <c>zabbix_sender</c>
/// sends without one. TLS is <c>-Tls</c> with <c>-PskIdentity</c>/<c>-Psk</c> or the certificate parameters, as
/// <c>zabbix_sender --tls-connect</c> takes it; without them, the connection's (<c>Connect-ZbxServer -TrapperTls</c>) when the
/// trapper is the connection's, and unencrypted when <c>-Server</c> names one.
/// </para>
/// </summary>
[Cmdlet(VerbsCommunications.Send, "ZbxData", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
[OutputType(typeof(ZabbixSenderResponse))]
public sealed class SendZbxDataCommand : ZabbixServerWireCmdlet
{
    /// <summary>The host the value belongs to, as configured in Zabbix.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    [Alias("Host")]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixHost>]
    public string? HostName { get; set; }

    /// <summary>The item key (<c>system.cpu.load[all,avg1]</c>), checked against the key's grammar when it binds.</summary>
    [Parameter(Mandatory = true, Position = 1, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNull]
    [ZabbixValue<ZabbixItemKey>(Required = true)]
    [ZabbixItemKeyCompleter(HostParameter = nameof(HostName))]
    public ZabbixItemKey? Key { get; set; }

    /// <summary>The value; an empty string is a value, as <c>zabbix_sender -o ''</c> sends it (a text or log item takes it).</summary>
    [Parameter(Mandatory = true, Position = 2, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNull]
    [AllowEmptyString]
    public string? Value { get; set; }

    /// <summary>When (a date, Unix seconds or <c>clock.ns</c>); now (to the nanosecond, never twice the same instant) when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixClock]
    public DateTimeOffset? Clock { get; set; }

    /// <summary>Nanoseconds within the second of <c>-Clock</c>, to 100 ns; the clock's own when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public int? Ns { get; set; }

    /// <summary>
    /// The server or proxy's trapper: <c>host</c> or <c>host:port</c> (port 10051 when omitted; an IPv6 address with a
    /// port is bracketed, <c>[::1]:10051</c>). Several are the nodes of one HA cluster, tried in order. The connection's
    /// (<c>Connect-ZbxServer -Trapper</c>), else the active HA node's, when omitted; given, no connection is needed.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    [ZabbixEndPoint]
    public DnsEndPoint[]? Server { get; set; }

    /// <summary>Sends without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override bool NeedsConnection => Server is null;

    /// <inheritdoc/>
    /// <remarks><c>-Server</c> may name another peer (a proxy's trapper), which the connection's TLS words are not for.</remarks>
    private protected override bool InheritsConnectionTls => Server is null;

    private readonly List<ZabbixValue> _items = [];

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (Clock is { } clock)
        {
            Add(Ns is { } ns ? ZabbixClockAttribute.WithNanoseconds(clock, ns) : clock);
            return;
        }
        // Now, to the 100 ns tick the clock gives, and never twice the same instant in the runspace (ZabbixContext.Stamp):
        // a value stamped at the whole second (ns 0) collides with the next one for the same item in that second on
        // history's (itemid, clock, ns) key, and the server skips it while its reply still says processed (7.0.31:
        // "skipped 1 duplicates").
        Add(ZabbixContext.Stamp(ConnectedOrNull?.Time ?? ZabbixContext.Time));
    }

    private void Add(DateTimeOffset time)
    {
        try
        {
            _items.Add(new ZabbixValue(HostName!, Key!.Value, Value!, time));
        }
        catch (FormatException refused)
        {
            WriteError(new ErrorRecord(refused, "ZabbixItemKeyInvalid", ErrorCategory.InvalidArgument, Key));
        }
    }

    /// <inheritdoc/>
    private protected override void FinishInput()
    {
        if (_items.Count == 0)
        {
            WriteWarning("no values to send");
            return;
        }
        if (!ShouldProcessUnlessForced($"{_items.Count} value(s)", "Send trapper data", Force)) return;
        // Read on the pipeline thread: the runspace's context is the thread's default runspace's.
        ZabbixConnection? connection = ConnectedOrNull;
        TimeProvider time = connection?.Time ?? ZabbixContext.Time;
        // With no connection the client logs to this command's own streams, as a connection's loggers do.
        using ZabbixCommandLoggers? own = connection is null ? new ZabbixCommandLoggers(time) : null;
        ILoggerFactory loggers = connection?.Loggers ?? own!.Factory;
        ZabbixConnectionOptions options = TrapperOptions;
        Progress.BeginBatch(_items.Count);
        ZabbixSenderResponse? partial = null;
        bool sending = false;
        Exception? stop = null;
        if (TryRun(async cancellationToken =>
            {
                IReadOnlyList<DnsEndPoint> nodes = await ResolveTrapperAsync(Server, cancellationToken).ConfigureAwait(false);
                // The client composes its connection from its options, follows a proxy group's redirects as zabbix_sender
                // does, and lives for the send: disposing it releases what certificate mode read.
                using ZabbixWireClient wire = ZabbixWireLinks.OpenClient(new ZabbixWireClientOptions
                {
                    Server = string.Join(';', nodes.Distinct().Select(ZabbixEndPoint.Format)),
                    Connection = options,
                    Resilience = ZabbixRetryParameters.Wire(this),
                }, loggers, time);
                // One call: the client frames the values itself (zabbix_sender's 250 a frame) and stops at a failed frame, as
                // zabbix_sender does. A frame that fails after earlier ones were taken is its ZabbixSenderIncompleteException:
                // the answer for the frames taken is the command's output, and the exception, which names the values the
                // server did not confirm and carries them (Unconfirmed), is its error, so a script sends only those again.
                try
                {
                    sending = true;
                    return await wire.SendAsync(_items, Progress, cancellationToken).ConfigureAwait(false);
                }
                catch (ZabbixSenderIncompleteException stopped) when (stopped.Delivered is { } delivered)
                {
                    partial = delivered;
                    ZabbixPipeline.Current?.Post(new OutputWrite(delivered));
                    throw;
                }
                catch (Exception failure)
                {
                    stop = failure;
                    throw;
                }
            }, out ZabbixSenderResponse? response, Server is null ? Connected.Name : string.Join(", ", Server.Select(ZabbixEndPoint.Format))))
        {
            Progress.Settle(response.Processed, response.Failed);
            WriteResult(response);
        }
        else
        {
            long rest = Math.Max(0, _items.Count - (partial?.Total ?? 0));
            if (!sending || IsUnsent(stop)) Progress.Settle(notSent: rest);
            else if (stop is ZabbixTrapperRefusedException) Progress.Settle(failed: rest);
            else Progress.Settle(partial?.Processed ?? 0, partial?.Failed ?? 0, unconfirmed: rest);
        }
    }

    // Nothing reached the trapper: the client refused a value before it sent any, or the wire marked the failure as one from
    // before the first byte was written (docs/adr/0014-connection-resilience.md, section 2).
    private static bool IsUnsent(Exception? failure) => failure is ArgumentException || failure?.Data["Zabbix.Unsent"] is true;
}
