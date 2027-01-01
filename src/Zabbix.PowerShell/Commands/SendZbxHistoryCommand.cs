// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Backfills historical values through the API (<c>history.push</c>) — for a known past clock, unlike <c>Send-ZbxData</c>'s live trapper push.</para>
/// </summary>
[Cmdlet(VerbsCommunications.Send, "ZbxHistory", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
[OutputType(typeof(ZabbixHistoryPushResult))]
public sealed class SendZbxHistoryCommand : ZabbixServerCmdlet
{
    /// <summary>The host the value belongs to.</summary>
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

    /// <summary>The value, as given: a string is sent as that string (never read as JSON), a number as a number.</summary>
    [Parameter(Mandatory = true, Position = 2, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNull]
    [AllowEmptyString]
    public object? Value { get; set; }

    /// <summary>When the value was collected (a date, Unix seconds or <c>clock.ns</c>) — the point of backfilling rather than sending live.</summary>
    [Parameter(Mandatory = true, ValueFromPipelineByPropertyName = true)]
    [ZabbixClock]
    public DateTimeOffset Clock { get; set; }

    /// <summary>Nanoseconds within the second; the clock's own when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public int? Ns { get; set; }

    /// <summary>Pushes without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    private readonly List<ZabbixHistoryPushRequest> _values = [];

    /// <inheritdoc/>
    private protected override void ProcessInput()
        => _values.Add(new ZabbixHistoryPushRequest { HostName = HostName, Key = Key, Value = ZabbixJsonShape.FromValue(Value), Clock = Ns is { } ns ? ZabbixClockAttribute.WithNanoseconds(Clock, ns) : Clock });

    /// <inheritdoc/>
    private protected override void FinishInput()
    {
        if (_values.Count == 0) return;
        if (!ShouldProcessUnlessForced($"{_values.Count} value(s)", "Push history", Force)) return;
        if (TryRun(async cancellationToken => await ZabbixClient.History.PushAsync(_values, cancellationToken).ConfigureAwait(false), out ZabbixHistoryPushResult? result, Connected.Name))
            WriteResult(result);
    }
}
