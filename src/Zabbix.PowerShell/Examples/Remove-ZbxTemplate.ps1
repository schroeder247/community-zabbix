# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Shop nginx
$null = New-ZbxTemplate -Host 'Shop nginx' -Group 'Templates/Web'

#region Delete a template by name
# -Name takes template names, -Id their ids, and the pipeline template objects. ConfirmImpact is High, so PowerShell
# asks first unless -Confirm:$false is given. Hosts linked to the template lose everything it brought (items,
# triggers...).
Remove-ZbxTemplate -Name 'Shop nginx' -Confirm:$false
#endregion

$null = New-ZbxTemplate -Host 'Shop nginx' -Group 'Templates/Web'

#region Delete every template of a template group, through the pipeline
# Get-ZbxTemplate writes template objects; Remove-ZbxTemplate binds each one. -WhatIf lists what would go.
Get-ZbxTemplate -Group 'Templates/Web' | Remove-ZbxTemplate -WhatIf
Get-ZbxTemplate -Group 'Templates/Web' | Remove-ZbxTemplate -Confirm:$false
Get-ZbxTemplate -Group 'Templates/Web' -IncludeTotalCount -First 0
#endregion
