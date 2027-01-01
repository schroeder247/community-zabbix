// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds one entry of a proxy's history data, for <c>New-ZbxProxyData -History</c>, <c>Send-ZbxProxyData</c> or a data provider's page.</para>
/// <para type="description">
/// Writes a <c>ZabbixProxyHistoryItem</c>:
/// sequence id, item id, clock, nanoseconds and value. With <c>-NotSupported</c> the item is not supported and the value
/// is the reason, as the SDK's own proxy sends it. It has no log-item fields (log timestamp, source, severity).
/// </para>
/// </summary>
/// <remarks>
/// <see cref="ZabbixProxyHistoryItem"/> is the wire shape (id, item id, clock, ns, value, state). The command is named
/// after what it writes; "Proxy" keeps it apart from the API's history commands (<c>Get-</c>,
/// <c>Send-</c> and <c>Clear-ZbxHistory</c>).
/// </remarks>
[Cmdlet(VerbsCommon.New, "ZbxProxyHistoryItem")]
[OutputType(typeof(ZabbixProxyHistoryItem))]
public sealed class NewZbxProxyHistoryItemCommand : ZabbixCmdlet
{
    /// <summary>The item's id.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    public ZabbixItemId ItemId { get; set; }

    /// <summary>The value.</summary>
    [Parameter(Mandatory = true, Position = 1, ValueFromPipelineByPropertyName = true)]
    [AllowEmptyString]
    public string Value { get; set; } = string.Empty;

    /// <summary>When (a date, Unix seconds or <c>clock.ns</c>); now by default.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixClock]
    public DateTimeOffset? Clock { get; set; }

    /// <summary>The nanoseconds within the second; a stamped sub-second value by default (history tables key on <c>(itemid, clock, ns)</c>, so a constant default would collide same-second pushes).</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public int? Ns { get; set; }

    /// <summary>Marks the item not supported (<see cref="ZabbixItemState.NotSupported"/>): <c>-Value</c> is then the reason.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixSwitchText]
    public SwitchParameter NotSupported { get; set; }

    /// <summary>The store's sequence id; auto-assigned when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public long? Id { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        DateTimeOffset clock = Clock ?? ZabbixContext.Stamp(ZabbixContext.Time);
        WriteResult(new ZabbixProxyHistoryItem(
            Id ?? ZabbixContext.NextProxySequence(),
            ItemId,
            Ns is { } ns ? ZabbixClockAttribute.WithNanoseconds(clock, ns) : clock,
            Value,
            NotSupported ? ZabbixItemState.NotSupported : null));
    }
}
