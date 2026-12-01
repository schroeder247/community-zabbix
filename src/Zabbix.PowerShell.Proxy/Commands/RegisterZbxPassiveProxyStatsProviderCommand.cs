// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a running passive-proxy session's <c>zabbix.stats</c> answerer.</para>
/// <para type="description">
/// The session keeps no internal counters of its own,
/// so a real answer needs a provider: the scriptblock runs on the session's own dedicated runspace, receiving the
/// request (its <c>Type</c>, <c>queue</c> for the queue's statistics, and the queue's <c>From</c> and <c>To</c>), then the
/// values of <c>-ArgumentList</c>; its last output, a dictionary (a <c>@{}</c> hashtable), becomes the reply's
/// <c>data</c> object, key by key, each value in the module's JSON shape (a date as Unix seconds).
/// </para>
/// </summary>
/// <remarks>
/// The session has no internal counters to answer from, so the provider's last output, a
/// <see cref="System.Collections.IDictionary"/> (a <c>@{}</c> hashtable), becomes the reply's <c>data</c> object, key
/// by key.
/// </remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxPassiveProxyStatsProvider")]
[OutputType(typeof(ZabbixPassiveProxySession))]
public sealed class RegisterZbxPassiveProxyStatsProviderCommand : ZabbixRegisterProxyScriptCommand<ZabbixPassiveProxySession>
{
    private protected override string Kind => "passive-proxy";

    private protected override string NotFoundErrorId => "ZabbixPassiveProxyNotFound";

    private protected override bool TryGetSession(string name, [NotNullWhen(true)] out ZabbixPassiveProxySession? session) => ZabbixContext.Sessions.TryGet(name, out session);

    private protected override void Register(ZabbixPassiveProxySession session, ScriptBlock scriptBlock, IReadOnlyList<object?> arguments) => session.RegisterStatsProvider(scriptBlock, arguments);
}
