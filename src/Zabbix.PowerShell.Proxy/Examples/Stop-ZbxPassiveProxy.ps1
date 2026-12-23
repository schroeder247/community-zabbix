# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Stops a passive proxy session.
.DESCRIPTION
The Stop-ZbxPassiveProxy cmdlet stops the passive proxy session named in -Name, or each session piped from
Get-ZbxPassiveProxy: it closes the listener, frees the port and drops the configuration and values the session
held. -WhatIf shows which session it would stop. It writes nothing.
#>
#region Stop a passive proxy
# -Name (position 0) is the name Start-ZbxPassiveProxy gave the session.
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Version (Get-ZbxApiVersion) -Port 30160
Stop-ZbxPassiveProxy -Name 'dmz-proxy'
#endregion

#region Stop every passive proxy session of this runspace
# Each session piped from Get-ZbxPassiveProxy binds -Name.
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Version (Get-ZbxApiVersion) -Port 30160
Get-ZbxPassiveProxy | Stop-ZbxPassiveProxy
#endregion
