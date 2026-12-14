# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxHttpTest -Name 'Web checkout' -Host 'web-01' -Step @{ name = 'Home page'; url = 'https://shop.example.com/'; status_codes = '200' }

<#
.SYNOPSIS
Changes web scenarios.
.DESCRIPTION
The Set-ZbxHttpTest cmdlet changes the web scenarios given to -Name, -Id or the pipeline (from Get-ZbxHttpTest), with
httptest.update; a setting whose parameter is not given keeps its value, -NewName renames, and -Step replaces every step
the scenario has.
With -PassThru the command reads the scenario back and writes it; without it, it writes nothing. -WhatIf shows what would
change.
#>
#region Check a scenario every five minutes
# A scenario piped from Get-ZbxHttpTest is the scenario to change.
Get-ZbxHttpTest -Name 'Web checkout' | Set-ZbxHttpTest -Delay '5m' -PassThru | Select-Object Name, Delay
#endregion

#region Replace a scenario's steps
# -Step replaces the whole list, so give every step the scenario should keep.
Get-ZbxHttpTest -Name 'Web checkout' | Set-ZbxHttpTest -Step @(
    New-ZbxHttpTestStep 'Home page' 'https://shop.example.com/' -StatusCodes '200'
    New-ZbxHttpTestStep 'Cart' 'https://shop.example.com/cart' -StatusCodes '200'
)
#endregion
