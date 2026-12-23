# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# A map with two image elements for the examples to work on.
$icon = (Get-ZbxImage -Name 'Server_(96)').ImageId
$null = New-ZbxMap -Name 'Office map' -Width 600 -Height 300 -Element @(
    New-ZbxMapElement -MapElementId 1 -ElementType Image -IconIdOff $icon -X 50 -Y 100 -Label 'Router'
    New-ZbxMapElement -MapElementId 2 -ElementType Image -IconIdOff $icon -X 400 -Y 100 -Label 'Switch')

#region Build an element record
# The builder writes a hashtable in the wire shape of one map element (selements); only the fields bound are set.
New-ZbxMapElement -MapElementId 1 -ElementType Image -ZIndex 2
#endregion

#region Bring a map's elements to the front
# An element with an existing -MapElementId updates that element in place, keeping its label and position;
# Set-ZbxMap -Element sends them all. -ZIndex (and -ShowLabel) need Zabbix 7.4 or later.
$elements = (Get-ZbxMap -Name 'Office map' -Include Elements).Elements |
    ForEach-Object { New-ZbxMapElement -MapElementId $_.MapElementId -ElementType $_.ElementType -ZIndex 10 }
$null = Set-ZbxMap -Name 'Office map' -Element $elements
(Get-ZbxMap -Name 'Office map' -Include Elements).Elements | Format-Table MapElementId, Label, X, Y, ZIndex
#endregion
