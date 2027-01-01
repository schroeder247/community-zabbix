// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds one result of a network discovery check, for a page of proxy data.</para>
/// <para type="description">
/// Writes a <c>ZabbixProxyDiscoveryItem</c>: what one check of a network discovery rule found at one address, for
/// <c>New-ZbxProxyData -Discovery</c> or a data provider. The service is up unless <c>-Down</c> is given. The rule and
/// the check are the server's own (<c>Get-ZbxNetworkDiscoveryRule</c>); the proxy reports against their ids.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.New, "ZbxProxyDiscoveryItem")]
[OutputType(typeof(ZabbixProxyDiscoveryItem))]
public sealed class NewZbxProxyDiscoveryItemCommand : ZabbixCmdlet
{
    /// <summary>The network discovery rule's id.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    public ZabbixNetworkDiscoveryRuleId NetworkDiscoveryRuleId { get; set; }

    /// <summary>The id of the rule's check that ran.</summary>
    [Parameter(Mandatory = true, Position = 1, ValueFromPipelineByPropertyName = true)]
    public ZabbixNetworkDiscoveryCheckId NetworkDiscoveryCheckId { get; set; }

    /// <summary>The address checked.</summary>
    [Parameter(Mandatory = true, Position = 2, ValueFromPipelineByPropertyName = true)]
    public IPAddress IPAddress { get; set; } = null!;

    /// <summary>The DNS name found for the address.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? Dns { get; set; }

    /// <summary>The port checked; 0, for a check with no port (ICMP ping), when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ValidateRange(0, 65535)]
    public int Port { get; set; }

    /// <summary>What the check read (an agent item's value, an SNMP value); empty for a check that only answers up or down.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [AllowEmptyString]
    public string? Value { get; set; }

    /// <summary>The service did not answer: it is reported down.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixSwitchText]
    public SwitchParameter Down { get; set; }

    /// <summary>Why the check could not run, when it could not.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? Error { get; set; }

    /// <summary>When (a date, Unix seconds or <c>clock.ns</c>); now by default.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixClock]
    public DateTimeOffset? Clock { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
        // Upstream's DOBJECT_STATUS_UP is 0 and DOBJECT_STATUS_DOWN is 1.
        => WriteResult(new ZabbixProxyDiscoveryItem(Clock ?? ZabbixContext.Stamp(ZabbixContext.Time), NetworkDiscoveryRuleId, NetworkDiscoveryCheckId, IPAddress, Dns, Port, Value, Down ? 1 : 0, Error));
}
