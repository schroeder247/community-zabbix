# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxUser -UserName 'jdoe' -Password (ConvertTo-SecureString 'Chang3-me-at-first-login!' -AsPlainText -Force) -Role 'User role' -UserGroup 'Operators'

#region Change a user's language and time zone
# -Name (position 0) takes the username (-Id the user's id, the pipeline a user object); a parameter not given keeps
# its value.
Set-ZbxUser -Name 'jdoe' -Language 'de_DE' -Timezone 'Europe/Berlin' -PassThru | Select-Object UserName, Language, Timezone
#endregion

#region Move a user to other user groups
# -UserGroup replaces the user's groups; give every group the user should stay in.
Set-ZbxUser -Name 'jdoe' -UserGroup 'Operators' -WhatIf
#endregion

#region Set a new password
# The password is a SecureString, never a plain string.
Set-ZbxUser -Name 'jdoe' -Password (ConvertTo-SecureString 'N3w-passw0rd-for-jdoe!' -AsPlainText -Force)
#endregion
