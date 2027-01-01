// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets the server's authentication settings (<c>authentication.get</c>).</para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxAuthentication")]
[OutputType(typeof(ZabbixAuthenticationSettings))]
public sealed class GetZbxAuthenticationCommand : ZabbixSingletonGetCmdlet<ZabbixAuthenticationSettings>
{
    /// <inheritdoc/>
    private protected override Task<ZabbixAuthenticationSettings> GetAsync(CancellationToken cancellationToken) => ZabbixClient.Authentication.GetAsync(cancellationToken);
}
