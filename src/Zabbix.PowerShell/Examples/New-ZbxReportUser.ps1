# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Send a report to a user, as that user sees it
# A user object binds its id from the pipeline; the result goes to New-ZbxReport -User. -Exclude leaves a member of a
# user group on the report's list out.
Get-ZbxUser -Name 'Admin' | New-ZbxReportUser
#endregion
