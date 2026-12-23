// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a running passive-proxy session's <c>zabbix.stats</c> answerer.</para>
/// <para type="description">
/// The session keeps no internal counters of its own,
/// so a real answer needs a provider: the scriptblock runs on the session's own dedicated runspace, receiving the
/// request (its <c>Type</c>, <c>Internal</c> or <c>Queue</c>, and the queue's <c>From</c> and <c>To</c>), then the values of
/// <c>-ArgumentList</c>. For the internal statistics, its last output, a <c>ZabbixServerStatistics</c> or a dictionary (a
/// <c>@{}</c> hashtable) of the reply's <c>data</c> keys, each value in the module's JSON shape (a date as Unix seconds), is
/// read as the wire client reads a proxy's statistics; for the queue, its last output is the count, a number. An answer
/// of another shape for the request's type is an error in the session's log, and the request is answered as with no
/// provider. A later registration replaces the provider, and <c>Unregister-ZbxPassiveProxyStatsProvider</c> removes it.
/// </para>
/// </summary>
/// <remarks>
/// The session has no internal counters to answer from, so the provider's last output answers: a
/// <see cref="ZabbixServerStatistics"/> or a <see cref="System.Collections.IDictionary"/> (a <c>@{}</c> hashtable) for the
/// internal statistics, a number for the queue.
/// </remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxPassiveProxyStatsProvider")]
[OutputType(typeof(ZabbixPassiveProxySession))]
public sealed class RegisterZbxPassiveProxyStatsProviderCommand : ZabbixRegisterProxyScriptCommand<ZabbixPassiveProxySession>
{
    /// <summary>The running passive-proxy session: the session object, or its name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixPassiveProxySession>]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public override ZabbixPassiveProxySession Session { get; set; } = null!;

    private protected override void Register(ZabbixPassiveProxySession session, ZabbixHandlerScript script, IReadOnlyList<object?> arguments) => session.RegisterStatsProvider(script, arguments);
}
