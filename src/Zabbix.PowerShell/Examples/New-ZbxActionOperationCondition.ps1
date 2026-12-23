# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Run an operation only while nobody has acknowledged the problem
# An operation's condition is checked when its step is due: this second step is skipped once the problem is acknowledged.
$unacknowledged = New-ZbxActionOperationCondition EventAcknowledged 0 -Operator Equal
New-ZbxActionOperation -OperationType Message -EscalationStepFrom 2 -EscalationStepTo 2 -OperationCondition $unacknowledged `
    -OperationMessageGroup (Get-ZbxUserGroup -Name 'Operators') -OperationMessage (New-ZbxActionMessage -DefaultMessage)
#endregion
