# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Request rate

#region Draw one item in a new graph
# The item object gives the graph item its id, and nothing else: the draw style is the graph item's own.
$line = Get-ZbxItem -Host 'web-01' -Name 'Requests' | New-ZbxGraphItem -Color '1A7C11' -DrawType GradientLine
New-ZbxGraph -Name 'Request rate' -GraphItem $line | Select-Object Name, Width, Height
#endregion

#region Draw the items of another graph again
# A graph item read from the server binds every field, so a graph can be copied under another name.
$copy = Get-ZbxGraph -Name 'Request rate' | Get-ZbxGraphItem | New-ZbxGraphItem
New-ZbxGraph -Name 'Request rate, tall' -Height 400 -GraphItem $copy | Select-Object Name, Height
#endregion
