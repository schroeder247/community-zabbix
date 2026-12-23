# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: asmith

#region Create a user in a user group
# -Password is a SecureString; -Role is required and, as -UserGroup, takes a name, an id or the object. The created user is read back and written to the pipeline.
$password = ConvertTo-SecureString 'Chang3-me-at-first-login!' -AsPlainText -Force
New-ZbxUser -UserName 'jdoe' -FirstName 'John' -LastName 'Doe' -Password $password -Role 'User role' -UserGroup 'Operators' |
    Select-Object UserId, UserName, FirstName, LastName, RoleId
#endregion

#region Give the new user an e-mail address to be notified on
# -Media takes one hashtable per media: the media type's id, the address(es) in SendTo, and optionally the
# severities by name (several separated by commas, or All; the API's bit mask binds too) and the period when it may be used.
$email = Get-ZbxMediaType -Name 'Email'
$password = ConvertTo-SecureString 'Chang3-me-at-first-login!' -AsPlainText -Force
$null = New-ZbxUser -UserName 'asmith' -FirstName 'Ann' -LastName 'Smith' -Password $password -Role 'User role' -UserGroup 'Operators' -Media @{ MediaTypeId = $email.MediaTypeId; SendTo = @('asmith@example.com'); Severity = 'High, Disaster'; Period = '1-5,08:00-18:00' }
Get-ZbxUser -Name 'asmith' -Include UserGroups | Select-Object UserName, @{ n = 'Groups'; e = { $_.UserGroups.Name -join ', ' } }
#endregion

#region Create users from a CSV file
# Each row (here inline; Import-Csv reads the same from a file) becomes one New-ZbxUser call with a random
# password, for users who sign in through LDAP or SAML. -WhatIf shows what would be created.
$rows = 'UserName,FirstName,LastName', '"jdoe",John,Doe' | ConvertFrom-Csv
$role = Get-ZbxRole -Name 'User role'
foreach ($row in $rows) {
    $random = ConvertTo-SecureString ([Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))) -AsPlainText -Force
    New-ZbxUser -UserName $row.UserName -FirstName $row.FirstName -LastName $row.LastName -Password $random -Role $role -UserGroup 'Operators' -WhatIf
}
#endregion
