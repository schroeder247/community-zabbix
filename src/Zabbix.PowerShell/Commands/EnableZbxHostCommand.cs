// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Starts monitoring hosts (<c>host.update status=0</c>).</para>
/// </summary>
[Cmdlet(VerbsLifecycle.Enable, "ZbxHost", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true)]
[OutputType(typeof(ZabbixHost))]
public sealed class EnableZbxHostCommand : ZabbixHostStatusCommand
{
    private protected override ZabbixHostStatus Status => ZabbixHostStatus.Enabled;

    private protected override string Doing => "enable";

    private protected override string Action => "Enable host";
}
