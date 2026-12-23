# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxHttpTest -Name 'Web checkout' -Host 'web-01' -Step (New-ZbxHttpTestStep 'Home page' 'https://shop.example.com/' -StatusCodes '200')
$null = New-ZbxHttpTest -Name 'Checkout' -Host 'web-01' -Step (New-ZbxHttpTestStep 'Home page' 'https://shop.example.com/' -StatusCodes '200')

<#
.SYNOPSIS
Deletes web scenarios.
.DESCRIPTION
The Remove-ZbxHttpTest cmdlet deletes the web scenarios given to -Name, -Id or the pipeline (from Get-ZbxHttpTest), with
httptest.delete, in one call when the pipeline ends; a name two hosts' scenarios share is an error, and neither goes. the items the scenarios made go with them. It asks for confirmation
for each scenario unless -Confirm:$false or -Force is given, and -WhatIf lists what would be deleted. It writes nothing.
#>
#region Delete a scenario by name
# -Name (position 0) takes the scenario's name, exact, as Zabbix stores it.
Remove-ZbxHttpTest -Name 'Checkout' -Confirm:$false
#endregion

#region Preview deleting every scenario of a host
# -WhatIf names each scenario the command would delete, and deletes nothing.
Get-ZbxHttpTest -Host 'web-01' | Remove-ZbxHttpTest -WhatIf
#endregion
