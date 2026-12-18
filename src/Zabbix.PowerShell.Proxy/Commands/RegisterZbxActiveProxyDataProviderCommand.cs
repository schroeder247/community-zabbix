// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a data provider on a running active-proxy session: asked for a
/// page before every upload.</para>
/// <para type="description">
/// The scriptblock runs on the session's own dedicated runspace, receiving the configuration held, then the values of
/// <c>-ArgumentList</c>; its last output, when it is a <c>ZabbixProxyDataPage</c>, is uploaded, merged with every other
/// registered provider's page, as the SDK's active proxy uploads its providers' pages: every second, and at once while
/// more is waiting. Several providers may be registered; each is asked before every upload. While the server has
/// disabled uploads, the session asks it with an empty page and asks no provider.
/// </para>
/// </summary>
/// <remarks>The page type is <see cref="ZabbixProxyDataPage"/>.</remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxActiveProxyDataProvider")]
[OutputType(typeof(ZabbixActiveProxySession))]
public sealed class RegisterZbxActiveProxyDataProviderCommand : ZabbixRegisterProxyScriptCommand<ZabbixActiveProxySession>
{
    /// <summary>The running active-proxy session: the session object, or its name (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [ZabbixSession<ZabbixActiveProxySession>]
    [ZabbixSessionCompleter<ZabbixActiveProxySession>]
    public override ZabbixActiveProxySession Session { get; set; } = null!;

    private protected override void Register(ZabbixActiveProxySession session, ScriptBlock scriptBlock, IReadOnlyList<object?> arguments) => session.RegisterDataProvider(scriptBlock, arguments);
}
