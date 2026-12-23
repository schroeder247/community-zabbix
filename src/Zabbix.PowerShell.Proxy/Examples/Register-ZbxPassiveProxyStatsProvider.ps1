# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Version (Get-ZbxApiInfo).Version -Port 30160

<#
.SYNOPSIS
Registers a scriptblock that answers zabbix.stats requests to a passive proxy session.
.DESCRIPTION
The Register-ZbxPassiveProxyStatsProvider cmdlet sets how the passive proxy session named in -Session answers a
zabbix.stats request, the statistics a server's zabbix[stats,...] item asks a proxy for. The session keeps no counters of
its own, so the scriptblock runs on the session's runspace with the request, whose Type is Internal for the internal
statistics and Queue for the queue's. For the internal statistics it returns a hashtable of the answer's data, read as the
wire client reads a proxy's statistics, or a ZabbixServerStatistics; for the queue, the count. It writes the session only
with -PassThru.
#>
#region Answer with a few statistics
# The hashtable's keys and values are the answer's data, as the requesting item reads them; a key the statistics don't
# model, site here, is passed on as it is. A queue request gets the count.
Register-ZbxPassiveProxyStatsProvider -Session 'dmz-proxy' -ScriptBlock {
    param($request)
    if ($request.Type -eq 'Queue') { return 0 }
    @{ version = '7.0.0'; site = 'dmz' }
}
#endregion

Stop-ZbxSession -Name 'dmz-proxy'
