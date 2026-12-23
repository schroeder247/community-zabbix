# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Chat webhook

#region Pass parameters to a webhook
# A webhook takes named parameters, whose macros the server resolves for each message.
$parameters = @(
    New-ZbxMediaTypeParameter -Name 'To' -Value '{ALERT.SENDTO}'
    New-ZbxMediaTypeParameter -Name 'Message' -Value '{ALERT.MESSAGE}'
)
New-ZbxMediaType -Name 'Chat webhook' -Type Webhook -Script 'return "OK";' -Parameter $parameters | Select-Object Name, Type
#endregion

#region Pass arguments to a script
# A script takes its arguments by position, counted from 0.
New-ZbxMediaTypeParameter -Position 0 -Value '{ALERT.SENDTO}'
New-ZbxMediaTypeParameter -Position 1 -Value '{ALERT.SUBJECT}'
#endregion
