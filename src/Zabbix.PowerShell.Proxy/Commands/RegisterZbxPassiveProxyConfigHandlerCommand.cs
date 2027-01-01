// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a running passive-proxy session's configuration handler: observes,
/// and may veto, every configuration the server pushes.</para>
/// <para type="description">
/// The scriptblock runs on the session's own dedicated
/// runspace (as <c>Register-ZbxAgentHandler</c> scriptblocks do), with the incoming and currently-held configuration
/// (<c>ZabbixProxyConfiguration</c>) as its first two arguments, then the values of <c>-ArgumentList</c>. Writing nothing,
/// <c>$null</c> or <c>$true</c> accepts the configuration. Writing a string that isn't blank, or <c>$false</c>, or
/// throwing, vetoes it: the string (or the exception's message) becomes the <c>"failed"</c> reply's <c>info</c>, and
/// the proxy keeps the configuration it already held. Any other object the scriptblock writes (a number a method call
/// leaked) is no answer: it is an error in the session's log and the configuration is accepted. A later registration
/// replaces the handler, and <c>Unregister-ZbxPassiveProxyConfigHandler</c> removes it.
/// </para>
/// </summary>
/// <remarks>
/// The runspace is <see cref="ZabbixScriptRunspace"/>, the same bridge <c>Register-ZbxAgentHandler</c> uses; the
/// configurations are <see cref="ZabbixProxyConfiguration"/>.
/// </remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxPassiveProxyConfigHandler")]
[OutputType(typeof(ZabbixPassiveProxySession))]
public sealed class RegisterZbxPassiveProxyConfigHandlerCommand : ZabbixRegisterProxyScriptCommand<ZabbixPassiveProxySession>
{
    /// <summary>The running passive-proxy session: the session object, or its name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixPassiveProxySession>]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public override ZabbixPassiveProxySession Session { get; set; } = null!;

    private protected override void Register(ZabbixPassiveProxySession session, ZabbixHandlerScript script, IReadOnlyList<object?> arguments) => session.RegisterConfigHandler(script, arguments);
}
