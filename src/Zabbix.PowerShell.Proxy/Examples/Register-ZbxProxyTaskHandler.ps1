# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Active
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -RefreshInterval '2s'
Start-Sleep -Seconds 3

<#
.SYNOPSIS
Registers a scriptblock that runs the tasks the server gives a running proxy session.
.DESCRIPTION
The Register-ZbxProxyTaskHandler cmdlet sets the task handler of the active or passive proxy session given in -Session: the
server hands a proxy tasks, such as a remote command, in the answer to an upload or when it polls the proxy, and the
session runs the scriptblock for each, on its own runspace, with the task as its argument. A remote command's result is the scriptblock's last
output; a scriptblock that throws reports a failure with the exception's message. A task that has no result in
Zabbix's protocol, such as a check-now task, runs the scriptblock and reports nothing. It writes the session only with
-PassThru. A session has one task handler: registering again replaces it, and Unregister-ZbxProxyTaskHandler removes it.
#>
#region Answer remote commands
# The task carries the command; the handler's output is what the server shows as the result. ParentTaskId is the
# server's id of the task. A remote command's text is the task's Command, with CommandType and ExecuteOn beside it,
# and HostId is the host it is for; the other properties are Type, Clock, Ttl, ItemId, AlertId, and the connection
# settings Port, AuthType, UserName, Password, PublicKey and PrivateKey.
Register-ZbxProxyTaskHandler -Session 'uplink' -ScriptBlock {
    param($task)
    "received task $($task.ParentTaskId)"
}
#endregion

#region Refuse every task
# Throwing reports the task as failed, with the message as its reason; -PassThru writes the session.
Register-ZbxProxyTaskHandler -Session 'uplink' -ScriptBlock { throw 'remote commands are disabled on this proxy' } -PassThru |
    Select-Object Name
#endregion

Stop-ZbxSession -Name 'uplink'
