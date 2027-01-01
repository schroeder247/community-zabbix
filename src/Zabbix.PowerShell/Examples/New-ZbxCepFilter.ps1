# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Choose the events a processing rule takes
# The filter goes to New-ZbxCepRule -Filter (Zabbix 8.0 and later).
New-ZbxCepFilter AndOr -Condition @(
    New-ZbxCepCondition EventName Like -EventName 'Interface'
    New-ZbxCepCondition TagValue Equal -Tag 'env' -TagValue 'prod'
)
#endregion
