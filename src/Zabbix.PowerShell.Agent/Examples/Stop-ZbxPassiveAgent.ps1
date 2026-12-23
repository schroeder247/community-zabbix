# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Stops a passive agent session.
.DESCRIPTION
The Stop-ZbxPassiveAgent cmdlet stops the passive agent session named in -Name, or each session piped from
Get-ZbxPassiveAgent: it closes the listener, frees the port, and removes the session from the runspace. A
session also stops when the runspace closes. -WhatIf shows which session it would stop, and it writes nothing.
#>
#region Stop a passive agent by name
# Closes the session's listener (the port is free again) and disposes the session.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Stop-ZbxPassiveAgent -Name 'web-agent'
@(Get-ZbxPassiveAgent).Count
#endregion

#region Stop every passive agent of this runspace
# Get-ZbxPassiveAgent writes each running session; Stop-ZbxPassiveAgent binds its Name from the pipeline.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Start-ZbxPassiveAgent -Name 'db-agent' -Hostname 'db-01' -AllowedPeer '127.0.0.1' -Port 30151
Get-ZbxPassiveAgent | Stop-ZbxPassiveAgent
@(Get-ZbxPassiveAgent).Count
#endregion

#region Preview a stop with -WhatIf
# -WhatIf names the session it would stop and leaves it listening. ConfirmImpact is Medium: -Confirm asks first.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Stop-ZbxPassiveAgent -Name 'web-agent' -WhatIf
Stop-ZbxPassiveAgent -Name 'web-agent'
#endregion
