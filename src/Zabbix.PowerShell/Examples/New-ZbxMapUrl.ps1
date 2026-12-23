# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Add a link to every host of a map
# The frontend shows the URL in the menu of each host element, with the macro resolved.
$wiki = New-ZbxMapUrl 'Runbook' 'https://wiki.example.com/hosts/{HOST.ID}' -ElementType Host
New-ZbxMap -Name 'Office map' -Width 600 -Height 300 -Url $wiki | Select-Object Name
#endregion
