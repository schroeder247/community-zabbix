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
/// <c>-ArgumentList</c>. What it writes is uploaded, merged with every other registered provider's, as the SDK's active
/// proxy uploads its providers' pages (every second, and at once while more is waiting): history items
/// (<c>New-ZbxProxyHistoryItem</c>), one or many, a whole page (<c>New-ZbxProxyData</c>), discovery, auto-registration
/// or availability items, or nothing for a turn with nothing to send. Anything else it writes is an error in the
/// session's log (<c>Get-ZbxActiveProxyLog</c>), and what it wrote of the right shape is still sent. What it writes
/// with <c>Write-Warning</c>, <c>Write-Information</c> or <c>Write-Verbose</c> goes to the session's log too.
/// </para>
/// <para type="description">
/// A provider is registered under <c>-ProviderName</c> (<c>Default</c> when omitted): registering again under the same
/// name replaces it, several providers each take their own name, each is asked before every upload, and
/// <c>Unregister-ZbxActiveProxyDataProvider</c> removes one. While the server has disabled uploads, the session asks it
/// with an empty page and asks no provider.
/// </para>
/// </summary>
/// <remarks>The page type is <see cref="ZabbixProxyDataPage"/>.</remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxActiveProxyDataProvider")]
[OutputType(typeof(ZabbixActiveProxySession))]
public sealed class RegisterZbxActiveProxyDataProviderCommand : ZabbixRegisterProxyScriptCommand<ZabbixActiveProxySession>
{
    /// <summary>The running active-proxy session: the session object, or its name (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixActiveProxySession>]
    [ZabbixSessionCompleter<ZabbixActiveProxySession>]
    public override ZabbixActiveProxySession Session { get; set; } = null!;

    /// <summary>
    /// The name the provider is registered under, which <c>Unregister-ZbxActiveProxyDataProvider</c> removes it by and the
    /// session's <c>DataProviders</c> lists; <c>Default</c> when omitted. Registering under a name that is taken replaces
    /// that provider, so running a script again does not register its provider twice; several providers each take a name
    /// of their own.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrWhiteSpace]
    public string ProviderName { get; set; } = ZabbixProxyScripts.DefaultProviderName;

    private protected override void Register(ZabbixActiveProxySession session, ZabbixHandlerScript script, IReadOnlyList<object?> arguments) => session.RegisterDataProvider(ProviderName, script, arguments);
}
