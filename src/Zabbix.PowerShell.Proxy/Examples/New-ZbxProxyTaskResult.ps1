# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Builds the result of a task the server gave a proxy.
.DESCRIPTION
The New-ZbxProxyTaskResult cmdlet builds the result of one task, such as a remote command, that the server handed a
proxy in the answer to an upload: the task it answers, the text the server shows, and -Failed when the task did not
succeed. It is one entry of the task results of a page, for New-ZbxProxyData -TaskResult, Send-ZbxProxyData -ProxyData or a
data provider's output. A session's task handler reports its own results; this cmdlet is for a script that runs the
tasks itself. Nothing is sent to the server.
#>
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Active

#region Answer the tasks an upload brought back
# The answer to an upload carries the tasks the server has for the proxy; each result names the task it answers, and
# the next upload carries the results.
$answer = Send-ZbxProxyData -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -ProxyData (New-ZbxProxyData)
$results = @($answer.Tasks | Where-Object { $_ } | New-ZbxProxyTaskResult -Info 'done')
if ($results) { New-ZbxProxyData -TaskResult $results | Send-ZbxProxyData -ProxyName 'proxy-01' -Server 'zabbix.example:10051' | Select-Object Response }
#endregion

#region Report a task that failed
# -Failed reports the task as failed, with -Info as the reason.
$answer = Send-ZbxProxyData -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -ProxyData (New-ZbxProxyData)
$answer.Tasks | Where-Object { $_ } | New-ZbxProxyTaskResult -Info 'remote commands are disabled on this proxy' -Failed |
    Select-Object ParentTaskId, Status, Info
#endregion
