// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets the frontend's global settings (<c>settings.get</c>).</para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxSetting")]
[OutputType(typeof(ZabbixSettingsRecord))]
public sealed class GetZbxSettingCommand : ZabbixSingletonGetCmdlet<ZabbixSettingsRecord>
{
    /// <inheritdoc/>
    private protected override Task<ZabbixSettingsRecord> GetAsync(CancellationToken cancellationToken) => ZabbixClient.Settings.GetAsync(cancellationToken);
}
