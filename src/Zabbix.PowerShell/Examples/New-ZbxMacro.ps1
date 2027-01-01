# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: web-03

#region Create a host with its macros
# The macro's name is written with or without {$ }.
$macros = @(
    New-ZbxMacro 'APP.PORT' '9090' -Description 'Port of the shop application'
    New-ZbxMacro 'APP.TIMEOUT' '5s'
)
New-ZbxHost -Name 'web-02' -Group 'Web servers' -Macro $macros | Out-Null
Get-ZbxUserMacro -Host 'web-02' | Select-Object Macro, Value
#endregion

#region Take the macros from a table
# Each row's Macro and Value columns bind by name, one macro for each row.
$macros = @'
Macro,Value
APP.PORT,8080
APP.TIMEOUT,10s
'@ | ConvertFrom-Csv | New-ZbxMacro
Set-ZbxTemplate -Name 'Web App' -Macro $macros
Get-ZbxUserMacro -Template 'Web App' | Select-Object Macro, Value
#endregion

#region Copy one host's macros to a new host
# A macro read from the server binds its name, value, type and description.
$macros = Get-ZbxUserMacro -Host 'web-01' | New-ZbxMacro
New-ZbxHost -Name 'web-03' -Group 'Web servers' -Macro $macros | Select-Object HostName
#endregion
