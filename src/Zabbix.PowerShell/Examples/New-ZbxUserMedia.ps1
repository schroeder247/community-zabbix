# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Create a user who is told of serious problems by e-mail
# The media type object binds its id. -Period keeps messages to working hours.
$media = Get-ZbxMediaType -Name 'Email' | New-ZbxUserMedia -SendTo 'jdoe@example.com' -Severity High, Disaster -Period '1-5,08:00-18:00'
New-ZbxUser -UserName 'jdoe' -Password (ConvertTo-SecureString 'Chang3-me-at-first-login!' -AsPlainText -Force) -Role 'User role' -UserGroup 'Operators' -Media $media |
    Select-Object UserName
#endregion
