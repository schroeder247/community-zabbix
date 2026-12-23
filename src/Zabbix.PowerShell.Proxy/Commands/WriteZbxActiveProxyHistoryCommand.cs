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
/// <para type="synopsis">Writes a value into a running active-proxy session's store, for the proxy to upload as <c>proxy data</c>.</para>
/// </summary>
[Cmdlet(VerbsCommunications.Write, "ZbxActiveProxyHistory", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
public sealed class WriteZbxActiveProxyHistoryCommand : ZabbixWriteProxyHistoryCommand<ZabbixActiveProxySession>
{
    /// <summary>The running active-proxy session: the session object, or its name (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>). A name no session has fails the binding.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixActiveProxySession>]
    [ZabbixSessionCompleter<ZabbixActiveProxySession>]
    public override ZabbixActiveProxySession Session { get; set; } = null!;

    private protected override string SessionKind => "active-proxy";

    private protected override string NotStartedErrorId => "ZabbixActiveProxyNotStarted";

    private protected override ZabbixStore<ZabbixValue>? StoreOf(ZabbixActiveProxySession session) => session.Store;

    private protected override ZabbixProxyAdmission AdmissionOf(ZabbixActiveProxySession session) => session.Admission;
}
