// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Removes the task handler of a running passive-proxy session.</para>
/// <para type="description">
/// The pair of <c>Register-ZbxPassiveProxyTaskHandler</c>: the session keeps running, and from the next task on a remote
/// command is reported back to the server as failed, as it is on a proxy that never had a handler. A session with no
/// handler registered is a non-terminating error.
/// </para>
/// </summary>
[Cmdlet(VerbsLifecycle.Unregister, "ZbxPassiveProxyTaskHandler", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public sealed class UnregisterZbxPassiveProxyTaskHandlerCommand : ZabbixUnregisterProxyScriptCommand<ZabbixPassiveProxySession>
{
    /// <summary>The running passive-proxy session: the session object, or its name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixPassiveProxySession>]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public override ZabbixPassiveProxySession Session { get; set; } = null!;

    private protected override string SessionName => Session.Name;

    private protected override string What => "task handler";

    private protected override bool IsRegistered => Session.HasTaskHandler;

    private protected override void Unregister() => _ = Session.UnregisterTaskHandler();
}
