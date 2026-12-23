# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Say what a media type sends for a problem and its recovery
# -Recovery says which message of the event source the template is for.
$templates = @(
    New-ZbxMessageTemplate Triggers Operation -Subject 'Problem: {EVENT.NAME}' -Message 'Started at {EVENT.TIME} on {HOST.NAME}'
    New-ZbxMessageTemplate Triggers RecoveryOperation -Subject 'Resolved: {EVENT.NAME}' -Message 'Lasted {EVENT.DURATION}'
)
New-ZbxMediaType -Name 'Mail relay' -Type Email -SmtpServer 'mail.example.com' -SmtpEmail 'zabbix@example.com' -MessageTemplate $templates |
    Select-Object Name, Type
#endregion
