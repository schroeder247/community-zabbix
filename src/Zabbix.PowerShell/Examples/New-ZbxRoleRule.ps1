# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Read-only operators

#region Create a role that sees problems and may not use the API
# With -UIDefaultAccess:$false, only the pages listed are allowed.
$rules = New-ZbxRoleRule -UIDefaultAccess:$false -UI (New-ZbxRoleAccess 'monitoring.problems' -Allowed) -ApiAccess:$false
New-ZbxRole -Name 'Read-only operators' -Type User -Rules $rules | Select-Object Name, Type
#endregion
