// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Removes the configuration handler of a running passive-proxy session, so every configuration the server pushes is accepted again.</para>
/// <para type="description">
/// The pair of <c>Register-ZbxPassiveProxyConfigHandler</c>: the session keeps running and keeps the configuration it
/// holds; the next configuration the server pushes is accepted without being shown to a scriptblock. A session with no
/// handler registered is a non-terminating error.
/// </para>
/// </summary>
[Cmdlet(VerbsLifecycle.Unregister, "ZbxPassiveProxyConfigHandler", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public sealed class UnregisterZbxPassiveProxyConfigHandlerCommand : ZabbixUnregisterProxyScriptCommand<ZabbixPassiveProxySession>
{
    /// <summary>The running passive-proxy session: the session object, or its name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixPassiveProxySession>]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public override ZabbixPassiveProxySession Session { get; set; } = null!;

    private protected override string SessionName => Session.Name;

    private protected override string What => "configuration handler";

    private protected override bool IsRegistered => Session.HasConfigHandler;

    private protected override void Unregister() => _ = Session.UnregisterConfigHandler();
}
