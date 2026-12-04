// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a data provider on a running passive-proxy session: asked for a
/// page before every <c>proxy data</c> pull.</para>
/// <para type="description">
/// The scriptblock runs on the session's own dedicated
/// runspace, receiving the configuration held, then the values of <c>-ArgumentList</c>; its last output, when it is a
/// <c>ZabbixProxyDataPage</c> (built with <c>New-ZbxProxyHistoryItem</c> and
/// <c>[Community.Zabbix.Proxy.ZabbixProxyDataPage]::new(...)</c>), is merged into the page the server pulls next. Several
/// providers may be registered; each is called every turn.
/// </para>
/// </summary>
/// <remarks>The page type is <see cref="ZabbixProxyDataPage"/>.</remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxPassiveProxyDataProvider")]
[OutputType(typeof(ZabbixPassiveProxySession))]
public sealed class RegisterZbxPassiveProxyDataProviderCommand : ZabbixRegisterProxyScriptCommand<ZabbixPassiveProxySession>
{
    /// <summary>The running passive-proxy session: the session object, or its name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ZabbixSession<ZabbixPassiveProxySession>]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public override ZabbixPassiveProxySession Session { get; set; } = null!;

    private protected override void Register(ZabbixPassiveProxySession session, ScriptBlock scriptBlock, IReadOnlyList<object?> arguments) => session.RegisterDataProvider(scriptBlock, arguments);
}
