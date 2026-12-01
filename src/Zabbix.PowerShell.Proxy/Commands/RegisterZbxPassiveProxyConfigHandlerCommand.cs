// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a running passive-proxy session's configuration handler: observes,
/// and may veto, every configuration the server pushes.</para>
/// <para type="description">
/// The scriptblock runs on the session's own dedicated
/// runspace (as <c>Register-ZbxAgentHandler</c> scriptblocks do), with the incoming and currently-held configuration
/// (<c>ZabbixProxyConfiguration</c>) as its first two arguments, then the values of <c>-ArgumentList</c>. Returning nothing (or <c>$null</c>) accepts
/// the configuration; returning a non-empty string, or throwing, vetoes it — the string (or the exception's message)
/// becomes the <c>"failed"</c> reply's <c>info</c>, and the proxy keeps the configuration it already held.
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
    private protected override string Kind => "passive-proxy";

    private protected override string NotFoundErrorId => "ZabbixPassiveProxyNotFound";

    private protected override bool TryGetSession(string name, [NotNullWhen(true)] out ZabbixPassiveProxySession? session) => ZabbixContext.Sessions.TryGet(name, out session);

    private protected override void Register(ZabbixPassiveProxySession session, ScriptBlock scriptBlock, IReadOnlyList<object?> arguments) => session.RegisterConfigHandler(scriptBlock, arguments);
}
