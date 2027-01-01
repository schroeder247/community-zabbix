# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Makes a connected server the current one.
.DESCRIPTION
The Set-ZbxContext cmdlet makes another connection of the runspace the current server, the one commands use when no
-Connection is given. It takes the connection's name or the object Connect-ZbxServer -PassThru wrote, changes this
runspace only, and sends nothing to a server. After Disconnect-ZbxServer closes the current server, no other becomes
current until Set-ZbxContext names one.
#>
#region Switch to a second server by its name
# The standby is added with -NoDefault, so the current server stays what it was until Set-ZbxContext names the standby.
Connect-ZbxServer -Uri 'https://zabbix.example/api_jsonrpc.php' -ApiToken $token -Name 'standby' -NoDefault
Set-ZbxContext standby
Get-ZbxApiInfo
#endregion

#region Switch back with the connection object
# Servers holds every connection by name; -PassThru writes the context, so the switch can be checked in one line.
$primary = (Get-ZbxContext).Servers.Values | Where-Object Name -ne 'standby' | Select-Object -First 1
(Set-ZbxContext -Connection $primary -PassThru).Current.Name
Disconnect-ZbxServer -Name 'standby'
#endregion
