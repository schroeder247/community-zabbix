# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-02' -Server 'zabbix.example:10051'
Register-ZbxAgentHandler -Session 'web-agent' -KeyName 'app.health' -ScriptBlock { 'ok' }
$null = Initialize-ZbxAgentHost -Session 'web-agent' -HostGroup 'Web servers'

<#
.SYNOPSIS
Adds an item to the session's host for every key the session now answers.
.DESCRIPTION
The Publish-ZbxAgentHost cmdlet compares the keys the agent session named in -Session answers, its built-in keys and
registered handlers, with the items of the host Initialize-ZbxAgentHost provisioned, and creates an item for each key
that has none. It never deletes an item: Unpublish-ZbxAgentHost -Stale removes the items it created for keys the session
no longer answers. It writes the host's status only with -PassThru, and -WhatIf shows what would
change.
#>
#region Publish a handler registered after the host was provisioned
# The new handler's key, app.version, gets its item. -ValueType sets the type of the items created for handler keys
# (Text when omitted, which stores any answer); the built-in keys always get their own.
Register-ZbxAgentHandler -Session 'web-agent' -KeyName 'app.version' -ScriptBlock { '2.4.1' }
Publish-ZbxAgentHost -Session 'web-agent' -ValueType Character -PassThru | ForEach-Object Items | Select-Object Key, HasLocalHandler
#endregion

Stop-ZbxActiveAgent -Name 'web-agent'
