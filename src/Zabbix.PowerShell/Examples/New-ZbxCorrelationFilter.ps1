# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Close an older problem of the same service
# Every condition must hold: the old and the new event carry the same value of the tag scope, and the new one env=prod.
$filter = New-ZbxCorrelationFilter And -Condition @(
    New-ZbxCorrelationCondition -Type EventTagPair -OldTag 'scope' -NewTag 'scope'
    New-ZbxCorrelationCondition -Type NewEventTagValue -Tag 'env' -Operator Equal -Value 'prod'
)
New-ZbxCorrelation -Name 'Disaster correlation' -Filter $filter -Operation (New-ZbxCorrelationOperation Old) | Select-Object Name, Status
#endregion
