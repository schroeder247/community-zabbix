// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Writes a value into a running passive-proxy session's store, for the server to pull as <c>proxy data</c>.</para>
/// </summary>
/// <remarks>
/// <c>Write</c>, not <c>Send</c>: the value goes into the session's own store, a target in this runspace, and the server
/// takes it with the next pull; nothing is delivered by this command (Learn, "Approved Verbs for PowerShell Commands").
/// </remarks>
[Cmdlet(VerbsCommunications.Write, "ZbxPassiveProxyHistory", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
public sealed class WriteZbxPassiveProxyHistoryCommand : ZabbixCmdlet
{
    /// <summary>The running passive-proxy session: the session object, or its name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixPassiveProxySession>]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public ZabbixPassiveProxySession Session { get; set; } = null!;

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

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        ZabbixPassiveProxySession session = Session;
        if (session.Store is not { } store)
        {
            WriteError(new ErrorRecord(new InvalidOperationException($"the passive-proxy session '{session.Name}' has no store (not started, or already stopped)"), "ZabbixPassiveProxyNotStarted", ErrorCategory.InvalidOperation, session.Name));
            return;
        }
        if (!ShouldProcess($"{HostName}/{Key}", "Write passive-proxy history")) return;
        // Now to the tick, from the runspace's one stamp: at the whole second, two values of an item in that second would
        // meet on history's (itemid, clock, ns) key, and the server would keep one (ZabbixContext.Stamp).
        DateTimeOffset clock = Clock ?? ZabbixContext.Stamp(ZabbixContext.Time);
        var value = new ZabbixValue(HostName!, Key!.Value, Value!, Ns is { } ns ? ZabbixClockAttribute.WithNanoseconds(clock, ns) : clock);
        // The store drops a value its configuration doesn't name and tells no one, so the refusal is said here, and the
        // pipeline goes on to the next value.
        if (!session.Admission.Knows(value))
        {
            WriteError(new ErrorRecord(new InvalidOperationException($"the configuration of passive-proxy session '{session.Name}' has no enabled item '{Key}' on a monitored host '{HostName}', so its store refuses the value"),
                "ZabbixProxyValueRefused", ErrorCategory.InvalidData, value));
            return;
        }
        TryRun(cancellationToken => store.WriteAsync(value, cancellationToken).AsTask(), session.Name);
    }
}
