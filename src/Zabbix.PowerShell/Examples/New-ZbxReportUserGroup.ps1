# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Send a report to a user group
# -AccessUserId says whose permissions the report is drawn with, for every member; the result goes to New-ZbxReport -UserGroup.
Get-ZbxUserGroup -Name 'Operators' | New-ZbxReportUserGroup -AccessUserId (Get-ZbxUser -Name 'Admin').UserId
#endregion
