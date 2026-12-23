# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Builds one network discovery result for a proxy to send.
.DESCRIPTION
The New-ZbxProxyDiscoveryItem cmdlet builds one result of a network discovery check, as a proxy reports it: the
discovery rule and check that ran, the address checked, and the value the service answered or -Down when it did not.
It is one entry of the discovery data of a page, for New-ZbxProxyData -NetworkDiscovery, Send-ZbxProxyData -ProxyData or a data
provider's output. Nothing is sent to the server.
#>
#region Report a service a discovery check found
# The ids are the server's ids of the discovery rule and of its check; the proxy reports what answered at one address.
New-ZbxProxyDiscoveryItem -NetworkDiscoveryRuleId 2 -NetworkDiscoveryCheckId 3 -IPAddress '192.0.2.10' -Port 10050 -Value 'web-01' |
    Select-Object IP, Port, Value, Status
#endregion

#region Report a service that did not answer
# -Down says the check found nothing at the address; -Clock stamps when it ran. The ids and the address bind by position.
New-ZbxProxyDiscoveryItem 2 3 '192.0.2.11' -Down -Clock (Get-Date).AddMinutes(-1) | Select-Object IP, Status, Clock
#endregion
