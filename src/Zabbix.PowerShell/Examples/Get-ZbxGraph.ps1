# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Request rate
$item = Get-ZbxItem -Host 'web-01' | Where-Object Key -EQ 'app.requests'
$null = New-ZbxGraph -Name 'Request rate' -Width 900 -Height 200 -GraphItem @{ ItemId = $item.ItemId; Color = '00AA00' }

#region Get the graphs of a host
# -Host takes a host's name, id or object. The result is a ZabbixGraph record.
Get-ZbxGraph -Host 'web-01' | Select-Object GraphId, Name, Width, Height, GraphType
#endregion

#region Show which items a graph draws
# -Include GraphItems adds the graph items (item id, colour, draw type); -Include Items would add the items themselves.
(Get-ZbxGraph -Name 'Request rate' -Include GraphItems).GraphItems | Select-Object ItemId, Color, DrawType
#endregion

#region Count the graphs a template provides
# -IncludeTotalCount asks the server for the number (graph.get's countOutput); -First 0 lets no graph through.
Get-ZbxGraph -Template 'Linux by Zabbix agent' -IncludeTotalCount -First 0
#endregion
