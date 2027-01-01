// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets what a connection talks to: the server's API version, the connection's name, its
/// endpoint, its trapper and how it authenticates.</para>
/// <para type="description">
/// Calls <c>apiinfo.version</c> and writes one <c>ZabbixApiInfo</c> object with <c>Version</c>, <c>Connection</c>
/// (the connection's name), <c>Endpoint</c> (the JSON-RPC URL), <c>Trapper</c> (where the server's own protocol goes, when
/// the connection names it) and <c>Credential</c> (how it authenticates, e.g. an API token). For the version alone, read
/// <c>(Get-ZbxApiInfo).Version</c>. It answers after every change of the server, since the version is asked for each time.
/// </para>
/// </summary>
/// <remarks>
/// <c>apiinfo.version</c> answers only the version. This command adds the endpoint and how the session authenticates —
/// everything one call about "what am I talking to" needs — composed from what
/// <see cref="ZabbixConnection"/>/<see cref="ZabbixClient"/> already carry rather than a new wire method (the API has
/// none: measured against <c>ui/include/classes/api/services/CAPIInfo.php</c>, 7.0–8.0).
/// </remarks>
[Cmdlet(VerbsCommon.Get, "ZbxApiInfo")]
[OutputType(typeof(ZabbixApiInfo))]
public sealed class GetZbxApiInfoCommand : ZabbixServerCmdlet
{
    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (TryRun(ZabbixClient.GetApiVersionAsync, out Version? version, Connected.Name))
            WriteResult(new ZabbixApiInfo { Version = version, Connection = Connected.Name, Endpoint = Connected.Endpoint, Trapper = Connected.Trapper ?? [], Credential = Connected.Credential.ToString()! });
    }
}
