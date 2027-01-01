# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = Set-ZbxHost 'web-01' -Template 'Web App'
$null = Get-ZbxTemplate -Name 'Web App' | New-ZbxItem -Name 'Uptime' -Key 'app.uptime' -Type Trapper -ValueType Unsigned

#region Get a template by name
# -Name matches the template's technical name exactly; HostName and VisibleName carry the API's host and name.
Get-ZbxTemplate -Name 'Web App' | Select-Object TemplateId, HostName, VisibleName
#endregion

#region Get the templates linked to a host
# -Host takes a host name, id or object.
Get-ZbxTemplate -Host 'web-01' | Select-Object TemplateId, HostName
#endregion

#region List the templates of a template group with their items
# -Group takes template group names, ids or objects; -Include Items adds each template's items.
Get-ZbxTemplate -Group 'Templates/Web' -Include Items |
    ForEach-Object { '{0}: {1}' -f $_.HostName, ($_.Items.Key -join ', ') }
#endregion

#region Inspect a built-in template's macros
# The -Include parameter adds related objects; here the macros that tune 'Linux by Zabbix agent'.
Get-ZbxTemplate -Name 'Linux by Zabbix agent' -Include Macros |
    ForEach-Object Macros | Select-Object -First 5 Macro, Value
#endregion
