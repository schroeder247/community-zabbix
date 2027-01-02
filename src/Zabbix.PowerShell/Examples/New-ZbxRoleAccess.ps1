# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Name the pages a role may open
# Each access is a name and whether it is allowed; -Allowed:$false denies it.
New-ZbxRoleAccess 'monitoring.problems' -Allowed
New-ZbxRoleAccess 'monitoring.latest_data' -Allowed:$false
#endregion
