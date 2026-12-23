// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a running active-proxy session's task handler: runs a task the
/// server hands back in an upload's acknowledgement.</para>
/// <para type="description">
/// The scriptblock runs on the session's own dedicated runspace, receiving the task (a <c>ZabbixProxyTask</c>), then the
/// values of <c>-ArgumentList</c>; for a remote command what it writes becomes the result's <c>info</c> text, each object on
/// a line of its own, reported back as a success; throwing reports a failure with the exception's message instead. The result goes with the next
/// upload, and again until the server takes it. A task with no result in Zabbix's protocol, such as check-now, runs the
/// scriptblock and reports nothing. Until a handler is registered, a remote command is reported back as failed. A later
/// registration replaces the handler, and <c>Unregister-ZbxActiveProxyTaskHandler</c> removes it.
/// </para>
/// </summary>
/// <remarks>The task type is <see cref="ZabbixProxyTask"/>.</remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxActiveProxyTaskHandler")]
[OutputType(typeof(ZabbixActiveProxySession))]
public sealed class RegisterZbxActiveProxyTaskHandlerCommand : ZabbixRegisterProxyScriptCommand<ZabbixActiveProxySession>
{
    /// <summary>The running active-proxy session: the session object, or its name (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixActiveProxySession>]
    [ZabbixSessionCompleter<ZabbixActiveProxySession>]
    public override ZabbixActiveProxySession Session { get; set; } = null!;

    private protected override void Register(ZabbixActiveProxySession session, ZabbixHandlerScript script, IReadOnlyList<object?> arguments) => session.RegisterTaskHandler(script, arguments);
}
