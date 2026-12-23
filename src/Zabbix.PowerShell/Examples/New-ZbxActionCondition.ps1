# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Web alerts

#region Build a condition and use it in a new action
# The builder only writes a hashtable in the wire shape of one filter condition; nothing reaches the server until
# New-ZbxAction sends it in -Filter. Operator MoreEqual with value 5 reads "severity is Disaster or higher".
$severity = New-ZbxActionCondition -ConditionType TriggerSeverity -Operator MoreEqual -Value 5
$notify = New-ZbxActionOperation -OperationType Message -OperationMessageGroup (Get-ZbxUserGroup -Name 'Operators') -OperationMessage @{ DefaultMessage = $true }
New-ZbxAction -Name 'Notify on disaster' -EventSource Triggers -Filter @{ EvaluationType = 'AndOr'; Conditions = @($severity) } -Operation $notify |
    Select-Object ActionId, Name, Status
#endregion

#region Combine several conditions with a custom formula
# -FormulaId labels each condition so the filter's formula can refer to it; -Value2 carries the tag name of an
# EventTagValue condition, -Value its value. Get-ZbxAction -Include Filter reads the stored filter back.
$conditions = @(
    New-ZbxActionCondition -ConditionType HostGroup -Operator Equal -Value (Get-ZbxHostGroup -Name 'Web servers').GroupId -FormulaId A
    New-ZbxActionCondition -ConditionType TriggerSeverity -Operator MoreEqual -Value 4 -FormulaId B
    New-ZbxActionCondition -ConditionType EventTagValue -Operator Equal -Value2 'env' -Value 'prod' -FormulaId C
)
$notify = New-ZbxActionOperation -OperationType Message -OperationMessageGroup (Get-ZbxUserGroup -Name 'Operators') -OperationMessage @{ DefaultMessage = $true }
$null = New-ZbxAction -Name 'Web alerts' -EventSource Triggers -Filter @{ EvaluationType = 'Expression'; Formula = 'A and (B or C)'; Conditions = $conditions } -Operation $notify
(Get-ZbxAction -Name 'Web alerts' -Include Filter).Filter.Conditions | Format-Table FormulaId, ConditionType, Operator, Value, Value2
#endregion
