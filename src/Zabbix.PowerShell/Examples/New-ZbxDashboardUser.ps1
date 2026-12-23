# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Share a private dashboard with a user
# A user object binds its id from the pipeline.
$share = Get-ZbxUser -Name 'Admin' | New-ZbxDashboardUser -Permission ReadWrite
New-ZbxDashboard -Name 'Ops overview' -Private -User $share -Page (New-ZbxDashboardPage) | Select-Object Name, Private
#endregion
