// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds a page of proxy data: history, network discovery, auto-registration, interface availability and task results.</para>
/// <para type="description">
/// Writes a <c>ZabbixProxyDataPage</c>, the five lists one <c>proxy data</c> exchange carries, each from the items its
/// own command builds (<c>New-ZbxProxyHistoryItem</c>, <c>New-ZbxProxyDiscoveryItem</c>,
/// <c>New-ZbxProxyAutoregistrationItem</c>, <c>New-ZbxProxyAvailabilityItem</c>, <c>New-ZbxProxyTaskResult</c>). Piped
/// items of any of the five kinds are gathered into one page. <c>Send-ZbxProxyData</c> sends a page, and a data
/// provider (<c>Register-ZbxProxyDataProvider</c>) may write one.
/// The proxy's name, its session and its version are not the page's: the command or session that sends it adds them.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.New, "ZbxProxyData")]
[OutputType(typeof(ZabbixProxyDataPage))]
public sealed class NewZbxProxyDataCommand : ZabbixCmdlet
{
    /// <summary>The history values (<c>New-ZbxProxyHistoryItem</c>).</summary>
    [Parameter(Position = 0)]
    [ValidateNotNull]
    public ZabbixProxyHistoryItem[]? History { get; set; }

    /// <summary>What network discovery found (<c>New-ZbxProxyDiscoveryItem</c>).</summary>
    [Parameter]
    [ValidateNotNull]
    public ZabbixProxyDiscoveryItem[]? NetworkDiscovery { get; set; }

    /// <summary>The hosts that registered themselves through the proxy (<c>New-ZbxProxyAutoregistrationItem</c>).</summary>
    [Parameter]
    [ValidateNotNull]
    public ZabbixProxyAutoregistrationItem[]? Autoregistration { get; set; }

    /// <summary>The availability of host interfaces the proxy checks (<c>New-ZbxProxyAvailabilityItem</c>).</summary>
    [Parameter]
    [ValidateNotNull]
    public ZabbixProxyAvailabilityItem[]? Availability { get; set; }

    /// <summary>The results of tasks the server gave the proxy (<c>New-ZbxProxyTaskResult</c>).</summary>
    [Parameter]
    [ValidateNotNull]
    public ZabbixProxyTaskResult[]? TaskResult { get; set; }

    /// <summary>
    /// Items of any of the five kinds, or pages, piped in: each goes to its own list of the one page written, after what
    /// the parameters gave.
    /// </summary>
    [Parameter(ValueFromPipeline = true)]
    [ValidateNotNull]
    public PSObject[]? InputObject { get; set; }

    private readonly List<PSObject> _piped = [];

    /// <inheritdoc/>
    private protected override void ProcessInput() => _piped.AddRange(InputObject ?? []);

    /// <inheritdoc/>
    private protected override void FinishInput()
    {
        var given = new ZabbixProxyDataPage(History, NetworkDiscovery, Autoregistration, Availability, TaskResult);
        ZabbixProxyDataPage page = ZabbixProxyScripts.ToPage([PSObject.AsPSObject(given), .. _piped], out IReadOnlyList<string> refused) ?? ZabbixProxyDataPage.Empty;
        Progress.Select(ZabbixProxyScripts.ItemCount(page));
        foreach (string type in refused)
        {
            WriteError(new ErrorRecord(new ArgumentException($"A page holds history, discovery, auto-registration and availability items and task results; a {type} is none of them."),
                "ZabbixProxyDataItemInvalid", ErrorCategory.InvalidArgument, type));
        }
        WriteResult(page);
    }
}
