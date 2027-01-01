# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Offer a list of values for a template's macro
# The host wizard shows the macro as a list with these choices (Zabbix 7.4 and later).
$config = New-ZbxMacroConfig List -Label 'Environment' -Option @(
    New-ZbxMacroConfigOption 'prod' 'Production'
    New-ZbxMacroConfigOption 'test' 'Test'
)
New-ZbxUserMacro -Template 'Web App' -Macro 'APP.ENV' -Value 'prod' -Configuration $config | Select-Object Macro, Value
#endregion
