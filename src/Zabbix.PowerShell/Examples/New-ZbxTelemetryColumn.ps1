# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Choose what a query is grouped by
# -AttributeKey picks one attribute of a column that holds many.
New-ZbxTelemetryColumn 'service_name'
New-ZbxTelemetryColumn 'span_attributes' 'http.route'
#endregion
