# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160

<#
.SYNOPSIS
Registers a scriptblock that runs the tasks the server gives a running passive proxy session.
.DESCRIPTION
The Register-ZbxPassiveProxyTaskHandler cmdlet sets the task handler of the passive proxy session named in -Session:
the server hands a proxy tasks, such as a remote command, when it polls the proxy, and the session runs the scriptblock
for each, on its own runspace, with the task as its argument. A remote command's result is everything the scriptblock
writes, one line for each object; a scriptblock that throws reports a failure with the exception's message. A task
that has no result in Zabbix's protocol, such as a check-now task, runs the scriptblock and reports nothing. A session
has one task handler: registering again replaces it, and Unregister-ZbxPassiveProxyTaskHandler removes it. It writes
the session only with -PassThru.
#>
#region Answer remote commands
# The task carries the command; the handler's output is what the server shows as the result.
Register-ZbxPassiveProxyTaskHandler -Session 'dmz-proxy' -ScriptBlock {
    param($task)
    "received task $($task.ParentTaskId)"
}
#endregion

#region Refuse every task
# Throwing reports the task as failed, with the message as its reason; -PassThru writes the session.
Register-ZbxPassiveProxyTaskHandler -Session 'dmz-proxy' -ScriptBlock { throw 'remote commands are disabled on this proxy' } -PassThru |
    Select-Object Name, HasTaskHandler
#endregion

Stop-ZbxPassiveProxy -Name 'dmz-proxy'
