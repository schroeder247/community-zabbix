# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Count the rows and average a column
# -Alias names the result in the item's value. Count needs no column.
New-ZbxTelemetryAggregate Count -Alias 'spans'
New-ZbxTelemetryAggregate Average 'duration' -Alias 'average'
#endregion
