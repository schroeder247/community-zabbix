// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Removes data providers from a running proxy session.</para>
/// <para type="description">
/// The pair of <c>Register-ZbxProxyDataProvider</c>: the session keeps running and stops asking the providers named
/// in <c>-ProviderName</c>, from its next upload on. Without <c>-ProviderName</c> it removes the provider registered without a name
/// (<c>Default</c>). The session's <c>DataProviders</c> property lists the names registered. A name no provider has is a
/// non-terminating error, and the others are still removed.
/// </para>
/// </summary>
[Cmdlet(VerbsLifecycle.Unregister, "ZbxProxyDataProvider", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public sealed class UnregisterZbxProxyDataProviderCommand : ZabbixCmdlet
{
    /// <summary>The running proxy session: the session object, or its name (the <c>-Name</c> it was started with). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixProxySession>]
    [ZabbixSessionCompleter<ZabbixProxySession>]
    public ZabbixProxySession Session { get; set; } = null!;

    /// <summary>The names the providers were registered under (<c>Register-ZbxProxyDataProvider -ProviderName</c>); <c>Default</c>, the provider registered without a name, when omitted.</summary>
    [Parameter(Position = 1, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrEmpty]
    public string[] ProviderName { get; set; } = [ZabbixProxyScripts.DefaultProviderName];

    /// <summary>Skips the confirmation prompt. <c>-WhatIf</c> still previews.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        ZabbixProxySession session = Session;
        foreach (string name in Visit(ProviderName))
        {
            if (!session.DataProviders.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                WriteError(new ErrorRecord(new ItemNotFoundException($"no data provider named '{name}' is registered on the proxy session '{session.Name}'"),
                    "ZabbixProxyHandlerNotFound", ErrorCategory.ObjectNotFound, name));
                continue;
            }
            if (ShouldProcessUnlessForced($"data provider '{name}' on session '{session.Name}'", "Unregister data provider", Force)) _ = session.UnregisterDataProvider(name);
        }
    }
}
