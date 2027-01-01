# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Create a media type
# An email media type sends through the SMTP server named here. The new media type is read back and written.
New-ZbxMediaType -Name 'Mail relay' -Type Email -SmtpServer 'mail.example.com' -SmtpHelo 'example.com' -SmtpEmail 'zabbix@example.com'
#endregion

#region Create an email media type that signs in to its server
# -Credential gives the SMTP user name and password as one credential (Get-Credential prompts for one), instead of
# -UserName and -Password; -SmtpAuthentication Password makes the server sign in with them.
$credential = [pscredential]::new('zabbix@example.com', (ConvertTo-SecureString 'Chang3-me-soon!' -AsPlainText -Force))
New-ZbxMediaType -Name 'Mail relay (signed in)' -Type Email -SmtpServer 'mail.example.com' -SmtpHelo 'example.com' `
    -SmtpEmail 'zabbix@example.com' -SmtpAuthentication Password -Credential $credential |
    Select-Object Name, SmtpAuthentication
#endregion
