# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Builds one host autoregistration for a proxy to send.
.DESCRIPTION
The New-ZbxProxyAutoregistrationItem cmdlet builds one autoregistration, as a proxy reports an active agent it heard
from and does not know: the host's name, the address and port it listens on, and the metadata an autoregistration
action matches. It is one entry of the autoregistration data of a page, for New-ZbxProxyData -Autoregistration,
Send-ZbxProxyData -ProxyData or a data provider's output. Nothing is sent to the server.
#>
#region Report an agent that asked for checks
# The host name is the agent's Hostname; the server runs its autoregistration actions for it.
New-ZbxProxyAutoregistrationItem -HostName 'web-02' -IPAddress '192.0.2.20' -Port 10050 | Select-Object HostName, IP, Port
#endregion

#region Carry the metadata an action matches
# -HostMetadata is what an autoregistration action's condition reads, such as an operating system or a role.
New-ZbxProxyAutoregistrationItem 'web-03' '192.0.2.21' -HostMetadata 'linux web' | Select-Object HostName, IP, HostMetadata
#endregion
