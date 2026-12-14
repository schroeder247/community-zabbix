# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Gets how many items are overdue on the server, and by how much.
.DESCRIPTION
The Get-ZbxQueue cmdlet asks the server's trapper for its queue (queue.get), the items whose values are late: by default
an overview of how many items of each item type are 5, 10, 30 seconds and longer overdue; with -ByProxy the same counts
per proxy; with -Details the overdue items themselves, most overdue first. It needs a Super admin's connection, whose
API token the trapper accepts as the session, and the trapper in -Server or the connection's. The trapper keys its rows
by id, so the cmdlet puts the names beside them: a row by proxy carries the proxy's name as Proxy beside its ProxyId,
and an overdue item its Item and Host names beside its ItemId. The tables show the names; a script reads either.
#>
#region Show the queue by item type
# Each row is one item type; the columns count the items overdue by more than 5, 10, 30, 60 and 300 seconds and 10 minutes.
Get-ZbxQueue -Server 'zabbix.example:10051'
#endregion

#region Show the queue by proxy
# Each row names its proxy; (server) is the items the server polls itself.
Get-ZbxQueue -Server 'zabbix.example:10051' -ByProxy
#endregion

#region List the most overdue items
# -Details lists the items themselves, each with its host and how long it has been overdue; -Limit caps the list (100 by default).
(Get-ZbxQueue -Server 'zabbix.example:10051' -Details -Limit 10).Items
#endregion
