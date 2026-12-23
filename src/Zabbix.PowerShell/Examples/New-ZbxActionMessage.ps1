# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Send the media type's own message
# -DefaultMessage sends the message template of the media type (New-ZbxMessageTemplate).
New-ZbxActionMessage -DefaultMessage
#endregion

#region Send a message of the operation's own
# -Subject and -Message are the text to send, with Zabbix's macros resolved by the server.
$message = New-ZbxActionMessage -Subject 'Problem: {EVENT.NAME}' -Message 'Host {HOST.NAME}: {EVENT.NAME}'
New-ZbxActionOperation -OperationType Message -OperationMessageGroup (Get-ZbxUserGroup -Name 'Operators') -OperationMessage $message
#endregion
