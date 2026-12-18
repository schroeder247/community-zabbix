// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The dynamic parameter <c>Set-ZbxHost</c> and <c>Set-ZbxTemplate</c> add when <c>-UnlinkTemplate</c> is given
/// (<see cref="IDynamicParameters"/>): <c>-Clear</c> says what unlinking does to what the templates created, so it
/// exists only beside the parameter it changes, as the cmdlet guidelines describe a dynamic parameter.
/// </summary>
public sealed class ZabbixClearParameters
{
    /// <summary>
    /// Also deletes what the unlinked templates created (their items, triggers, graphs and discovery rules) instead of
    /// keeping it. Asks for confirmation first unless <c>-Force</c> or <c>-Confirm:$false</c> is given.
    /// </summary>
    [Parameter]
    public SwitchParameter Clear { get; set; }
}
