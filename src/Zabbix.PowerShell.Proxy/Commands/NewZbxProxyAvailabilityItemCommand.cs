// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds the availability of one host interface, for a page of proxy data.</para>
/// <para type="description">
/// Writes a <c>ZabbixProxyAvailabilityItem</c>: whether a host interface the proxy checks answers, for
/// <c>New-ZbxProxyData -Availability</c> or a data provider. The server shows it as the interface's availability, with
/// <c>-Error</c> as the reason when it is not available.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.New, "ZbxProxyAvailabilityItem")]
[OutputType(typeof(ZabbixProxyAvailabilityItem))]
public sealed class NewZbxProxyAvailabilityItemCommand : ZabbixCmdlet
{
    /// <summary>The host interface's id (<c>Get-ZbxHostInterface</c>).</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    public ZabbixHostInterfaceId InterfaceId { get; set; }

    /// <summary>Whether the interface answers: <c>Available</c>, <c>Unavailable</c> or <c>Unknown</c>.</summary>
    [Parameter(Mandatory = true, Position = 1, ValueFromPipelineByPropertyName = true)]
    public ZabbixAvailability Available { get; set; }

    /// <summary>Why the interface is not available.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? Error { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
        => WriteObject(new ZabbixProxyAvailabilityItem(InterfaceId, Available, Error));
}
