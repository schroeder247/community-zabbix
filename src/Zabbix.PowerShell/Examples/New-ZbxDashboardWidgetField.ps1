# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Show one host group's problems in a widget
# A field is a type, a name and a value: Group says the value is a host group's id. A list's fields are numbered.
$group = Get-ZbxHostGroup -Name 'Web servers'
$widget = New-ZbxDashboardWidget 'problems' -Name 'Web problems' -Width 36 -Height 5 -Field @(
    New-ZbxDashboardWidgetField Group 'groupids.0' $group.GroupId
    New-ZbxDashboardWidgetField Int32 'show_lines' 10
)
New-ZbxDashboard -Name 'Ops overview' -Page (New-ZbxDashboardPage -Widget $widget) | Select-Object Name
#endregion
