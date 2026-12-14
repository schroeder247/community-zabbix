# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Passive -Address '10.0.0.40' -Port '10051' -Host 'db-01'

<#
.SYNOPSIS
Finds the trapper a host's values must be sent to.
.DESCRIPTION
The Resolve-ZbxTrapperEndpoint cmdlet says where values for each host given or piped in must go: for a host monitored by
a proxy, the proxy's own address and port, and for a host in a proxy group, those of the proxy the group assigned it;
otherwise the server's trapper, the one given to Connect-ZbxServer -Trapper or else the active high-availability node's.
It is the rule the Zabbix frontend uses, and never guesses a port. Where each host is monitored is read from the server,
not from the object piped in. It writes one object per host with HostName, HostId, ProxyId, Address, Port and Nodes, and
sends nothing to the trapper itself.
#>
#region Find where to send a host's values
# The server monitors web-01 itself, so the answer is the server's trapper.
Resolve-ZbxTrapperEndpoint -Host 'web-01'
#endregion

#region Find the trappers of a group's hosts
# The proxy proxy-01 monitors db-01, so its values go to the proxy's address.
Get-ZbxHost -Group 'Linux servers' | Resolve-ZbxTrapperEndpoint | Select-Object HostName, Address, Port
#endregion
