// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a running passive-proxy session's task handler: runs a task the
/// server sends with its <c>proxy tasks</c> and <c>proxy data</c> requests.</para>
/// <para type="description">
/// The scriptblock runs on the session's own dedicated runspace, receiving the task (a <c>ZabbixProxyTask</c>), then the
/// values of <c>-ArgumentList</c>; for a remote command what it writes becomes the result's <c>info</c> text, each object on
/// a line of its own, reported back as a success; throwing reports a failure with the exception's message instead. The server takes the result with its next
/// request. A task with no result in Zabbix's protocol, such as check-now, runs the
/// scriptblock and reports nothing. Until a handler is registered, a remote command is reported back as failed. A later
/// registration replaces the handler, and <c>Unregister-ZbxPassiveProxyTaskHandler</c> removes it.
/// </para>
/// </summary>
/// <remarks>The task type is <see cref="ZabbixProxyTask"/>.</remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxPassiveProxyTaskHandler")]
[OutputType(typeof(ZabbixPassiveProxySession))]
public sealed class RegisterZbxPassiveProxyTaskHandlerCommand : ZabbixRegisterProxyScriptCommand<ZabbixPassiveProxySession>
{
    /// <summary>The running passive-proxy session: the session object, or its name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixPassiveProxySession>]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public override ZabbixPassiveProxySession Session { get; set; } = null!;

    private protected override void Register(ZabbixPassiveProxySession session, ZabbixHandlerScript script, IReadOnlyList<object?> arguments) => session.RegisterTaskHandler(script, arguments);
}
