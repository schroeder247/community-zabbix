// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Writes a value into a running passive-proxy session's store, for the server to pull as <c>proxy data</c>.</para>
/// </summary>
[Cmdlet(VerbsCommunications.Write, "ZbxPassiveProxyHistory", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
public sealed class WriteZbxPassiveProxyHistoryCommand : ZabbixWriteProxyHistoryCommand<ZabbixPassiveProxySession>
{
    /// <summary>The running passive-proxy session: the session object, or its name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixPassiveProxySession>]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public override ZabbixPassiveProxySession Session { get; set; } = null!;

    private protected override string SessionKind => "passive-proxy";

    private protected override string NotStartedErrorId => "ZabbixPassiveProxyNotStarted";

    private protected override ZabbixStore<ZabbixValue>? StoreOf(ZabbixPassiveProxySession session) => session.Store;

    private protected override ZabbixProxyAdmission AdmissionOf(ZabbixPassiveProxySession session) => session.Admission;
}
