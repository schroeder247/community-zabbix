# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Icons by system

#region Choose map icons by the host's operating system
# The first mapping whose expression matches the inventory field gives the host its icon; every other host takes -DefaultIcon.
$server = Get-ZbxImage -Name 'Server_(96)'
$linux = New-ZbxIconMapping -IconId $server.ImageId -Expression 'Linux' -InventoryLink OS
New-ZbxIconMap -Name 'Icons by system' -DefaultIcon $server -Mapping $linux | Select-Object Name
#endregion
