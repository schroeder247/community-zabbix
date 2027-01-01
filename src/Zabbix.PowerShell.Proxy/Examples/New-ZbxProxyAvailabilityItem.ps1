# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Builds one host interface availability for a proxy to send.
.DESCRIPTION
The New-ZbxProxyAvailabilityItem cmdlet builds the availability of one host interface, as a proxy reports whether the
agent, SNMP, IPMI or JMX interface it polls answers: the interface's id, the state, and the error when it does not
answer. It is one entry of the interface availability of a page, for New-ZbxProxyData -Availability,
Send-ZbxProxyData -ProxyData or a data provider's output. Nothing is sent to the server.
#>
#region Report an interface that answers
# The interface id is the server's; the frontend shows the state against the host.
$interface = Get-ZbxHostInterface -Host 'web-01' | Select-Object -First 1
New-ZbxProxyAvailabilityItem -InterfaceId $interface.InterfaceId -Available True | Select-Object InterfaceId, Available
#endregion

#region Report an interface that does not answer
# -Error is the reason the frontend shows. The id and the state bind by position.
$interface = Get-ZbxHostInterface -Host 'web-01' | Select-Object -First 1
New-ZbxProxyAvailabilityItem $interface.InterfaceId False -Error 'Get value from agent failed: cannot connect' |
    Select-Object InterfaceId, Available, Error
#endregion
