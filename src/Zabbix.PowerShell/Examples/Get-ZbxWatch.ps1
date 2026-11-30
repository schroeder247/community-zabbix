# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
Start-ZbxWatch -Name 'requests' -HostName 'web-01' -Key 'app.requests'
Start-ZbxWatch -Name 'linux' -Group 'Linux servers'

<#
.SYNOPSIS
Gets the running watches of the session.
.DESCRIPTION
The Get-ZbxWatch cmdlet writes the watches Start-ZbxWatch started in this runspace, or the one named in -Name: each
with its name, when it started, how many reads succeeded and failed, and how many values its readers dropped. It reads
only the runspace's own watches and sends nothing to the server.
#>
#region List the running watches
# SucceededPollCount and FailedPollCount count the watch's reads of the server.
Get-ZbxWatch | Select-Object Name, Started, SucceededPollCount, FailedPollCount
#endregion

#region Check whether a reader lost values
# DroppedCount counts the values a slow Receive-ZbxWatch reader lost to its full buffer.
(Get-ZbxWatch -Name 'requests').DroppedCount
#endregion

Get-ZbxWatch | Stop-ZbxWatch
