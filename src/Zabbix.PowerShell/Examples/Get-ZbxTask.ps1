# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Gets the tasks the server still tracks.
.DESCRIPTION
The Get-ZbxTask cmdlet reads tasks with task.get: the diagnostic and proxy configuration reload requests made with
Invoke-ZbxCheckNow, Invoke-ZbxDiagnostic or Sync-ZbxProxyConfig, with their status and, for a diagnostic, its result. It writes
every task the server still tracks, or the tasks with the ids in -Id or piped in; tasks have no name or -Filter. The
server answers task.get to a super admin only, and never with a check-now task. It needs a connection made with
Connect-ZbxServer.
#>
#region Follow a diagnostic task
# Invoke-ZbxDiagnostic writes the task it created; piped, Get-ZbxTask reads it again.
Invoke-ZbxDiagnostic | Get-ZbxTask | Select-Object TaskId, Type, Status, Clock
#endregion

#region List every task the server still tracks
# The server forgets a task some time after it is done.
Get-ZbxTask | Select-Object TaskId, Type, Status
#endregion
