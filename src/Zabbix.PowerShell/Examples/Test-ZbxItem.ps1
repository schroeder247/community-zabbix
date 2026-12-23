# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Collects an item's value on the server without saving it.
.DESCRIPTION
The Test-ZbxItem cmdlet asks the server's trapper to run an item's collection and preprocessing (item.test), as the
Test button of the frontend's item form does, and writes the result: the value, or the error that stopped it, and what
each preprocessing step made of it. -Data is the request: a ZabbixItemTestRequest, or what the frontend sends, the
item, its host and the test options, as a hashtable keyed by the server's field names or the request's member names. It
saves nothing, so an item can be tried before it is created. It needs the trapper in -Server or the connection's.
#>
#region Test a calculated item's formula
# The request's item takes the item type and the value type by name (the API's numbers bind too: 15 is a calculated
# item, 0 a float). The server evaluates Parameters, the formula, and writes the result.
Test-ZbxItem -Server 'zabbix.example:10051' -Data @{
    Item       = @{ ItemType = 'Calculated'; Key = 'app.total'; ValueType = 'Float'; Parameters = '1+1' }
    Conditions = @{ SkipValueTypeCheck = $false; State = 'Normal' }
}
#endregion
