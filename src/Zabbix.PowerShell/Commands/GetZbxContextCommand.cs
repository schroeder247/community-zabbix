// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets the session's context: its connections and the current one.</para>
/// <para type="description">Each runspace has its own context; a job or a parallel branch starts unconnected.</para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxContext")]
[OutputType(typeof(ZabbixContext))]
public sealed class GetZbxContextCommand : ZabbixCmdlet
{
    /// <inheritdoc/>
    private protected override void ProcessInput() => WriteResult(ZabbixContext);
}
