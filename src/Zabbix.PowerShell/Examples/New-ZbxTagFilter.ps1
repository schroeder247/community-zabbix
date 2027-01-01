# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Find objects by the value of a tag
# Like matches a tag whose value contains the text. Every Get- command of tagged objects takes the filter as -Tag.
Get-ZbxHost -Tag (New-ZbxTagFilter 'env' 'pro' -Operator Like) | Select-Object HostName
#endregion

#region Find objects that lack a tag
# NotExists needs no value. Several filters must all match.
$filters = @(
    New-ZbxTagFilter 'env' 'prod'
    New-ZbxTagFilter 'maintenance' -Operator NotExists
)
Get-ZbxHost -Tag $filters | Select-Object HostName
#endregion

#region Write the common filters without this command
# A hashtable is a tag equal to a value, and a name alone a tag that exists.
Get-ZbxHost -Tag @{ env = 'prod' } | Select-Object HostName
Get-ZbxHost -Tag 'env' | Select-Object HostName
#endregion
