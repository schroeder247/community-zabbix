# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.DESCRIPTION
The Disconnect-ZbxServer cmdlet closes a connection, or the current one, and removes it from the session's context; a
call still in flight on it finishes first. It takes the connection as every command's -Connection does: the object
Connect-ZbxServer -PassThru wrote, given or piped, or its name. -Name closes a connection by its name, and when no
connection has the name it writes a non-terminating error, which -ErrorAction governs. When it closes the current
connection, no connection is current until Connect-ZbxServer makes one. It sends no logout, so an API token stays valid,
and it writes nothing.
#>
$null = Connect-ZbxServer -Uri 'https://zabbix.example/api_jsonrpc.php' -ApiToken $token -Name 'staging' -NoDefault

#region Close a named connection
# The name is the one the connection was given by Connect-ZbxServer -Name (or its endpoint's host:port). A call still in
# flight on it finishes first. Without a connection, the current server is closed.
Disconnect-ZbxServer 'staging'
(Get-ZbxContext).Servers.Keys
#endregion

#region Close a connection a script opened, even when the script fails
# The object -PassThru wrote is the connection itself: given back, or piped, in a finally block it closes that
# connection, and not one opened under its name since.
$staging = Connect-ZbxServer -Uri 'https://zabbix.example/api_jsonrpc.php' -ApiToken $token -Name 'staging' -NoDefault -PassThru
try {
    Get-ZbxHost -Group 'Linux servers' -Connection $staging -IncludeTotalCount -First 0
}
finally {
    Disconnect-ZbxServer $staging
}
#endregion

#region Close a connection only if it is open
# -Name writes a non-terminating error when no connection has the name, so a cleanup that may run after the connection
# closed silences it.
Disconnect-ZbxServer -Name 'staging' -ErrorAction SilentlyContinue
#endregion
