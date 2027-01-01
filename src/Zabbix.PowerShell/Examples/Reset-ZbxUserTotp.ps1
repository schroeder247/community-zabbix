# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxUser -UserName 'jdoe' -Password (ConvertTo-SecureString 'Chang3-me-at-first-login!' -AsPlainText -Force) -Role 'User role' -UserGroup 'Operators'

<#
.SYNOPSIS
Resets users' one-time password secrets.
.DESCRIPTION
The Reset-ZbxUserTotp cmdlet deletes the time-based one-time password secret of the users given to -Name, -Id or the
pipeline with user.resettotp, so each enrolls a new authenticator at the next login, for a lost or replaced
phone. Every user the pipeline brings is reset in one call. The command writes the users only with -PassThru, and
-WhatIf shows what it would reset.
#>
#region Reset a user's authenticator
# -Name (position 0) takes the user's name; -Id takes the id.
Reset-ZbxUserTotp -Name 'jdoe'
#endregion

#region Preview resetting every user of a group
# -WhatIf names each user the command would reset, and resets nothing.
Get-ZbxUser -UserGroup 'Operators' | Reset-ZbxUserTotp -WhatIf
#endregion
