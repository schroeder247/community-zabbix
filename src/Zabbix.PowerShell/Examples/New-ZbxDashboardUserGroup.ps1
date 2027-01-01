# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Share a dashboard and a map with a user group
# A user group object binds its id from the pipeline; the same share serves New-ZbxDashboard and New-ZbxMap.
$share = Get-ZbxUserGroup -Name 'Operators' | New-ZbxDashboardUserGroup -Permission Read
New-ZbxDashboard -Name 'Ops overview' -Private -UserGroup $share -Page (New-ZbxDashboardPage) | Select-Object Name, Private
New-ZbxMap -Name 'Office map' -Width 600 -Height 300 -Private -UserGroup $share | Select-Object Name, Private
#endregion
