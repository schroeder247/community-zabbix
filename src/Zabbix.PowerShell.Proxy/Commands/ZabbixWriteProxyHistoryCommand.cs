// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// The shared body of <c>Write-ZbxActiveProxyHistory</c> and <c>Write-ZbxPassiveProxyHistory</c>: one value into the running
/// session's own store, refused with an error when the configuration the proxy holds has no item for it.
/// </summary>
/// <remarks>
/// <c>Write</c>, not <c>Send</c>: the value goes into the session's own store, a target in this runspace, and the server
/// has it with a later upload or pull; nothing is delivered by the command (Learn, "Approved Verbs for PowerShell Commands").
/// </remarks>
/// <typeparam name="TSession">The kind of session the command writes to.</typeparam>
public abstract class ZabbixWriteProxyHistoryCommand<TSession> : ZabbixCmdlet
    where TSession : class, IZabbixSession
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixWriteProxyHistoryCommand()
    {
    }

    /// <summary>
    /// The running session, or its name. Abstract so the derived command declares it with the binding and the completer of its
    /// kind, <c>[ZabbixSession&lt;TSession&gt;]</c> and <c>[ZabbixSessionCompleter&lt;TSession&gt;]</c>, which a generic base can't name.
    /// </summary>
    public abstract TSession Session { get; set; }

    /// <summary>The host the value belongs to, as configured in Zabbix.</summary>
    [Parameter(Mandatory = true, Position = 1, ValueFromPipelineByPropertyName = true)]
    [Alias("Host")]
    [ValidateNotNullOrWhiteSpace]
    public string? HostName { get; set; }

    /// <summary>The item key (<c>system.cpu.load[all,avg1]</c>), checked against the key's grammar when it binds.</summary>
    [Parameter(Mandatory = true, Position = 2, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNull]
    [ZabbixValue<ZabbixItemKey>]
    public ZabbixItemKey? Key { get; set; }

    /// <summary>The value.</summary>
    [Parameter(Mandatory = true, Position = 3, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNull]
    public string? Value { get; set; }

    /// <summary>When (a date, Unix seconds or <c>clock.ns</c>); now (to the nanosecond, never twice the same instant) when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixClock]
    public DateTimeOffset? Clock { get; set; }

    /// <summary>Nanoseconds within the second; the clock's own when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public int? Ns { get; set; }

    /// <summary>The proxy's kind as a sentence says it (<c>active-proxy</c>).</summary>
    private protected abstract string SessionKind { get; }

    /// <summary>The error id of a session that has no store: not started, or stopped.</summary>
    private protected abstract string NotStartedErrorId { get; }

    /// <summary>The session's store; <see langword="null"/> when it isn't running.</summary>
    /// <param name="session">The session.</param>
    private protected abstract ZabbixStore<ZabbixValue>? StoreOf(TSession session);

    /// <summary>What the session's store takes now.</summary>
    /// <param name="session">The session.</param>
    private protected abstract ZabbixProxyAdmission AdmissionOf(TSession session);

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        TSession session = Session;
        if (StoreOf(session) is not { } store)
        {
            WriteError(new ErrorRecord(new InvalidOperationException($"the {SessionKind} session '{session.Name}' has no store (not started, or already stopped)"), NotStartedErrorId, ErrorCategory.InvalidOperation, session.Name));
            return;
        }
        if (!ShouldProcess($"{HostName}/{Key}", $"Write {SessionKind} history")) return;
        // Now to the tick, from the runspace's one stamp: at the whole second, two values of an item in that second would
        // meet on history's (itemid, clock, ns) key, and the server would keep one (ZabbixContext.Stamp).
        DateTimeOffset clock = Clock ?? ZabbixContext.Stamp(ZabbixContext.Time);
        var value = new ZabbixValue(HostName!, Key!.Value, Value!, Ns is { } ns ? ZabbixClockAttribute.WithNanoseconds(clock, ns) : clock);
        // The store drops a value its configuration doesn't name and tells no one, so the refusal is said here, and the
        // pipeline goes on to the next value.
        if (!AdmissionOf(session).Knows(value))
        {
            WriteError(new ErrorRecord(new InvalidOperationException($"the configuration of {SessionKind} session '{session.Name}' has no enabled item '{Key}' on a monitored host '{HostName}', so its store refuses the value"),
                "ZabbixProxyValueRefused", ErrorCategory.InvalidData, value));
            return;
        }
        TryRun(cancellationToken => store.WriteAsync(value, cancellationToken).AsTask(), session.Name);
    }
}
