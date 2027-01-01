// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds one host's auto-registration, for a page of proxy data.</para>
/// <para type="description">
/// Writes a <c>ZabbixProxyAutoregistrationItem</c>: a host that announced itself to the proxy, with the address it
/// listens on and its metadata, for <c>New-ZbxProxyData -Autoregistration</c> or a data provider. The server runs its
/// auto-registration actions on it.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.New, "ZbxProxyAutoregistrationItem")]
[OutputType(typeof(ZabbixProxyAutoregistrationItem))]
public sealed class NewZbxProxyAutoregistrationItemCommand : ZabbixCmdlet
{
    /// <summary>The host's name, as it announced it.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    [Alias("Host")]
    [ValidateNotNullOrWhiteSpace]
    public string HostName { get; set; } = null!;

    /// <summary>The address the host listens on.</summary>
    [Parameter(Position = 1, ValueFromPipelineByPropertyName = true)]
    public IPAddress? IPAddress { get; set; }

    /// <summary>The DNS name the host listens on.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? Dns { get; set; }

    /// <summary>The port the host listens on; the server's default (10050) when omitted, 0 or empty.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ValidateRange(0, 65535)]
    public int? Port { get; set; }

    /// <summary>The host's metadata (Zabbix's <c>HostMetadata</c>), which auto-registration actions match.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? HostMetadata { get; set; }

    /// <summary>Which of the address and the DNS name the server connects to (Zabbix's <c>HostInterface</c> rule); the server's default when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixProxyAutoregistrationConnection? ConnectTo { get; set; }

    /// <summary>How the host's connection was protected when it announced itself; not reported when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixTlsConnectMode? TlsAccepted { get; set; }

    /// <summary>When (a date, Unix seconds or <c>clock.ns</c>); now by default.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixClock]
    public DateTimeOffset? Clock { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
        => WriteResult(new ZabbixProxyAutoregistrationItem(Clock ?? ZabbixContext.Stamp(ZabbixContext.Time), HostName, IPAddress, Dns, Port is 0 ? null : Port, HostMetadata, ConnectTo, TlsAccepted));
}
