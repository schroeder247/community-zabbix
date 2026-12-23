# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$password = ConvertTo-SecureString 'Chang3-me-at-first-login!' -AsPlainText -Force
$null = New-ZbxUser -UserName 'jdoe' -Password $password -Role 'User role' -UserGroup 'Operators'

#region Delete a user by name
# -Name takes usernames, -Id user ids, and the pipeline user objects. ConfirmImpact is High, so PowerShell asks first
# unless -Confirm:$false is given. A user still named in an action's operations cannot be deleted (the API refuses).
Remove-ZbxUser -Name 'jdoe' -Confirm:$false
#endregion

$null = New-ZbxUser -UserName 'jdoe' -Password $password -Role 'User role' -UserGroup 'Operators'

#region Delete every member of a user group, through the pipeline
# Get-ZbxUser -UserGroup writes the group's users; Remove-ZbxUser binds each one and deletes them in one call.
# Run it with -WhatIf first to see what would go.
Get-ZbxUser -UserGroup 'Operators' | Remove-ZbxUser -WhatIf
Get-ZbxUser -UserGroup 'Operators' | Remove-ZbxUser -Confirm:$false
Get-ZbxUser -UserGroup 'Operators' -IncludeTotalCount -First 0
#endregion
