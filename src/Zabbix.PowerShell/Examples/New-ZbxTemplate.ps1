# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Shop nginx; Web App Nginx; Shop nginx status
#region Create a template in a template group
# -Host is the template's technical name; -Group takes template group names, ids or objects. The created
# template is read back and written.
New-ZbxTemplate -Host 'Shop nginx' -Group 'Templates/Web' | Select-Object TemplateId, HostName
#endregion

#region Create a template that links another, with tags and a macro
# -LinkedTemplate nests templates: 'Web App Nginx' brings along everything 'Shop nginx' has. -Tag and
# -Macro take hashtables shaped like the API's objects.
New-ZbxTemplate -Host 'Web App Nginx' -Group 'Templates/Web' -LinkedTemplate 'Shop nginx' `
    -Description 'Nginx in front of the shop' -Tag @{ Tag = 'class'; Value = 'software' } `
    -Macro @{ Macro = '{$NGINX.PORT}'; Value = '8080' } | Out-Null
Get-ZbxTemplate -Name 'Web App Nginx' -Include ParentTemplates, Tags, Macros |
    Select-Object HostName, Description,
        @{ n = 'Links'; e = { $_.ParentTemplates.HostName } },
        @{ n = 'Macros'; e = { $_.Macros.Macro } }
#endregion

Remove-ZbxTemplate -Name 'Web App Nginx', 'Shop nginx' -Confirm:$false

#region Create a template, give it an item and link it to a host
# The written template can be piped on: New-ZbxItem binds -HostId from its TemplateId.
$template = New-ZbxTemplate -Host 'Shop nginx status' -Group 'Templates/Web'
$template | New-ZbxItem -Name 'Nginx status' -Key 'nginx.status' -Type Trapper -ValueType Text | Out-Null
Set-ZbxHost 'web-01' -Template $template | Out-Null
Get-ZbxItem -Host 'web-01' -Name 'Nginx*' | Select-Object HostId, Name, Key
#endregion
