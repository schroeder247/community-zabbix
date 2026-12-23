# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Keep the failed requests of one service
# The filter goes to New-ZbxTelemetryQuery -Filter.
New-ZbxTelemetryFilter And -Condition @(
    New-ZbxTelemetryCondition 'service_name' -Operator Equal -Value 'checkout'
    New-ZbxTelemetryCondition 'span_attributes' -AttributeKey 'http.response.status_code' -Operator Equal -Value '500'
)
#endregion
