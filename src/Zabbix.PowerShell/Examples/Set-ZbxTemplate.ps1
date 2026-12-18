# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Describe a template
# -Name (position 0) takes the template's name, -Id its id, and the pipeline the template object.
Set-ZbxTemplate -Name 'Web App' -Description 'Monitors the web application tier' -PassThru | Select-Object HostName, Description
#endregion

#region Set a template's macros
# -Macro replaces the template's macros; a host linked to the template inherits them unless it sets its own.
Set-ZbxTemplate -Name 'Web App' -Macro @{ macro = '{$APP.PORT}'; value = '8080' }, @{ macro = '{$APP.TIMEOUT}'; value = '5s' }
#endregion
