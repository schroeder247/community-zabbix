# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Add a macro to a host
# -Host takes the host's name, id or object. The created macro is read back and written.
New-ZbxUserMacro -Host 'web-01' -Macro '{$APP.NAME}' -Value 'shop' -Description 'Application name' |
    Select-Object HostMacroId, Macro, Value, Description
#endregion

#region Add the same macro to every host of a group, through the pipeline
# A piped host binds -Host by its HostId property.
Get-ZbxHost -Group 'Linux servers' | New-ZbxUserMacro -Macro '{$APP.TIMEOUT}' -Value '30s' |
    Select-Object HostId, Macro, Value
#endregion

#region Store a secret in a macro
# -Type Secret stores the value write-only: the API never returns it, so Value reads back empty.
New-ZbxUserMacro -Host 'db-01' -Macro '{$DB.PASSWORD}' -Value 'S3cret!' -Type Secret |
    Select-Object Macro, Type, Value
#endregion

#region Add a macro to a template
# -Template takes the template in place of -Host; hosts linked to the template inherit the macro.
New-ZbxUserMacro -Template 'Web App' -Macro '{$APP.PORT}' -Value '80' |
    Select-Object HostId, Macro, Value
#endregion
