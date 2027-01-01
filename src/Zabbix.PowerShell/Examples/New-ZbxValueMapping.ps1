# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Show words for a service's states
# A mapping compares with Equal when no -Type is given; Default is every value no other mapping matches.
$mappings = @(
    New-ZbxValueMapping '0' 'Stopped'
    New-ZbxValueMapping '1' 'Running'
    New-ZbxValueMapping -Type Default -NewValue 'Unknown'
)
New-ZbxValueMap -Host 'web-01' -Name 'Service state' -Mapping $mappings | Select-Object Name
#endregion

#region Take the mappings from a table
# Each row's Value and NewValue columns bind by name.
@'
Value,NewValue
1,up
2,down
'@ | ConvertFrom-Csv | New-ZbxValueMapping
#endregion
