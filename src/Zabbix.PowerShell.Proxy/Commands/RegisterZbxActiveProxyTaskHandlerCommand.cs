// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Management.Automation;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a running active-proxy session's task handler: runs a task the
/// server hands back in an upload's acknowledgement.</para>
/// <para type="description">
/// The scriptblock runs on the session's own dedicated runspace, receiving the task (a <c>ZabbixProxyTask</c>), then the
/// values of <c>-ArgumentList</c>; for a remote command its last output becomes the result's <c>info</c> text, reported
/// back as a success — throwing reports a failure with the exception's message instead. The result goes with the next
/// upload, and again until the server takes it. A task with no result in Zabbix's protocol, such as check-now, runs the
/// scriptblock and reports nothing. Until a handler is registered, a remote command is reported back as failed. A later
/// registration replaces the handler.
/// </para>
/// </summary>
/// <remarks>The task type is <see cref="ZabbixProxyTask"/>.</remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxActiveProxyTaskHandler")]
[OutputType(typeof(ZabbixActiveProxySession))]
public sealed class RegisterZbxActiveProxyTaskHandlerCommand : ZabbixRegisterProxyScriptCommand<ZabbixActiveProxySession>
{
    private protected override string Kind => "active-proxy";

    private protected override string NotFoundErrorId => "ZabbixActiveProxyNotFound";

    private protected override bool TryGetSession(string name, [NotNullWhen(true)] out ZabbixActiveProxySession? session) => ZabbixContext.Sessions.TryGet(name, out session);

    private protected override void Register(ZabbixActiveProxySession session, ScriptBlock scriptBlock, IReadOnlyList<object?> arguments) => session.RegisterTaskHandler(scriptBlock, arguments);
}
