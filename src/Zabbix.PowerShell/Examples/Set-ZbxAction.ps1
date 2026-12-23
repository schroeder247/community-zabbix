# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Notify on

$condition = New-ZbxActionCondition -ConditionType TriggerSeverity -Operator MoreEqual -Value 5
$notify = New-ZbxActionOperation -OperationType Message -OperationMessageGroup (Get-ZbxUserGroup -Name 'Operators') -OperationMessage @{ DefaultMessage = $true }
$null = New-ZbxAction -Name 'Notify on disaster' -EventSource Triggers -Filter @{ EvaluationType = 'AndOr'; Conditions = @($condition) } -Operation $notify

#region Disable an action
# -Name takes the action's name (-Id its id, the pipeline the object); only the parameters given are sent
# (action.update). With -PassThru the changed action is read back and written to the pipeline; without it nothing is.
Set-ZbxAction -Name 'Notify on disaster' -Status Disabled -PassThru | Select-Object Name, Status
#endregion

#region Enable every action a search finds, through the pipeline
# Get-ZbxAction writes action objects; Set-ZbxAction binds each one and updates them in one batched call.
Get-ZbxAction -Name 'Notify on*' | Set-ZbxAction -Status Enabled -PassThru | Select-Object Name, Status
#endregion

#region Replace the filter
# -Filter replaces the whole filter: here the action is narrowed to severity High or above on 'Web servers' hosts.
$conditions = @(
    New-ZbxActionCondition -ConditionType TriggerSeverity -Operator MoreEqual -Value 4
    New-ZbxActionCondition -ConditionType HostGroup -Operator Equal -Value (Get-ZbxHostGroup -Name 'Web servers').GroupId
)
Set-ZbxAction -Name 'Notify on disaster' -Filter @{ EvaluationType = 'And'; Conditions = $conditions }
(Get-ZbxAction -Name 'Notify on disaster' -Include Filter).Filter.Conditions | Format-Table ConditionType, Operator, Value
#endregion
