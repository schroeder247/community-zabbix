// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Removes the statistics provider of a running passive-proxy session.</para>
/// <para type="description">
/// The pair of <c>Register-ZbxPassiveProxyStatsProvider</c>: the session keeps running, and answers the next
/// <c>zabbix.stats</c> request with an empty data object, as it does before a provider is registered. A session with no
/// provider registered is a non-terminating error.
/// </para>
/// </summary>
[Cmdlet(VerbsLifecycle.Unregister, "ZbxPassiveProxyStatsProvider", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public sealed class UnregisterZbxPassiveProxyStatsProviderCommand : ZabbixUnregisterProxyScriptCommand<ZabbixPassiveProxySession>
{
    /// <summary>The running passive-proxy session: the session object, or its name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixPassiveProxySession>]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public override ZabbixPassiveProxySession Session { get; set; } = null!;

    private protected override string SessionName => Session.Name;

    private protected override string What => "statistics provider";

    private protected override bool IsRegistered => Session.HasStatsProvider;

    private protected override void Unregister() => _ = Session.UnregisterStatsProvider();
}
