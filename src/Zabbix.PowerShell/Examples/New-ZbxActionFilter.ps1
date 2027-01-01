# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Build a filter from conditions
# AndOr joins conditions of one type with or, and conditions of different types with and. The filter is the -Filter of
# New-ZbxAction; nothing reaches the server until then.
New-ZbxActionFilter AndOr -Condition @(
    New-ZbxActionCondition -ConditionType TriggerSeverity -Operator MoreEqual -Value 4
    New-ZbxActionCondition -ConditionType EventTagValue -Value2 'env' -Operator Equal -Value 'prod'
)
#endregion

#region Join the conditions with a formula of your own
# Expression takes a formula over the conditions' -FormulaId letters.
$filter = New-ZbxActionFilter Expression -Formula 'A and (B or C)' -Condition @(
    New-ZbxActionCondition -ConditionType HostGroup -Operator Equal -Value (Get-ZbxHostGroup -Name 'Web servers').GroupId -FormulaId A
    New-ZbxActionCondition -ConditionType TriggerSeverity -Operator MoreEqual -Value 4 -FormulaId B
    New-ZbxActionCondition -ConditionType EventTagValue -Value2 'env' -Operator Equal -Value 'prod' -FormulaId C
)
$notify = New-ZbxActionOperation -OperationType Message -OperationMessageGroup (Get-ZbxUserGroup -Name 'Operators') -OperationMessage (New-ZbxActionMessage -DefaultMessage)
New-ZbxAction -Name 'Notify on disaster' -EventSource Triggers -Filter $filter -Operation $notify | Select-Object Name, Status
#endregion
