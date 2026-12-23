# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Count a service's failed requests by route
# The query goes to New-ZbxItem -Query, for an item that reads application data (Zabbix 8.0 and later).
New-ZbxTelemetryQuery Traces `
    -Column (New-ZbxTelemetryColumn 'span_attributes' 'http.route') `
    -AggregatedColumn (New-ZbxTelemetryAggregate Count -Alias 'failed') `
    -Filter (New-ZbxTelemetryFilter And -Condition (New-ZbxTelemetryCondition 'service_name' -Operator Equal -Value 'checkout'))
#endregion
