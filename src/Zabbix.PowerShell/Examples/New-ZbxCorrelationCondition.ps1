# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Close stale web problems

#region Build a condition and use it in a new correlation
# The command builds one condition; New-ZbxCorrelationFilter joins conditions into the correlation's -Filter. This
# rule closes the old problem when a new event with the same "scope" tag value arrives (operation Old; New closes the new event instead).
$sameScope = New-ZbxCorrelationCondition -Type EventTagPair -OldTag 'scope' -NewTag 'scope'
New-ZbxCorrelation -Name 'Disaster correlation' -Filter (New-ZbxCorrelationFilter AndOr -Condition $sameScope) -Operation (New-ZbxCorrelationOperation Old) |
    Select-Object CorrelationId, Name, Status
#endregion

#region Combine conditions on tags and host group
# NewEventTag checks that the new event has a tag, NewEventHostgroup that it comes from a host group (-GroupId),
# NewEventTagValue compares a tag's value (-Operator). EvaluationType 'And' requires all of them.
$conditions = @(
    New-ZbxCorrelationCondition -Type NewEventTag -Tag 'resolved'
    New-ZbxCorrelationCondition -Type NewEventHostgroup -Operator Equal -GroupId (Get-ZbxHostGroup -Name 'Web servers').GroupId
    New-ZbxCorrelationCondition -Type NewEventTagValue -Tag 'env' -Operator Equal -Value 'prod'
)
$null = New-ZbxCorrelation -Name 'Close stale web problems' -Filter (New-ZbxCorrelationFilter And -Condition $conditions) -Operation (New-ZbxCorrelationOperation Old), (New-ZbxCorrelationOperation New)
(Get-ZbxCorrelation -Name 'Close stale web problems' -Include Filter).Filter.Conditions | Format-Table Type, Tag, Operator, Value, GroupId
#endregion
