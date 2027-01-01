# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = Get-ZbxHost -Name 'db-01' | New-ZbxUserMacro -Macro '{$APP.PORT}' -Value '5432'

#region List a host's macros
# -Host takes a host name, id or object; the result is the host's own macros (not inherited or global ones).
Get-ZbxUserMacro -Host 'web-01' | Select-Object HostMacroId, Macro, Value, Type
#endregion

#region Find one macro on every host of a group, through the pipeline
# A piped host binds -Host by its HostId. Macro names are matched here with Where-Object on the Macro property.
Get-ZbxHost -Group 'Linux servers' | Get-ZbxUserMacro |
    Where-Object Macro -EQ '{$APP.PORT}' |
    Select-Object HostId, Macro, Value
#endregion

#region Search macros by part of their name
# A -Name with * is a pattern; a bare name gets its {$...} braces, as everywhere a macro name is taken.
Get-ZbxUserMacro -Host 'web-01', 'db-01' -Name 'APP.*' -Include Hosts |
    Select-Object @{ n = 'Host'; e = { $_.Hosts.HostName } }, Macro, Value
#endregion

#region List the global macros
# -Global reads the server-wide macros (Administration > Macros) instead of host and template macros.
Get-ZbxUserMacro -Global | Select-Object Macro, Value, Description
#endregion
