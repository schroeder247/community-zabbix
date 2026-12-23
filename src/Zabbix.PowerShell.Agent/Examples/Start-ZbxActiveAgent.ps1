# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Active items for the agent on web-01, then wait until the server's configuration cache has loaded them (up to
# CacheUpdateFrequency, 10 s by default): a trapper item created after them receives a probe value once it has (a cache
# that still holds a deleted host of the same name accepts values too, so check that the value reached this item).
$web = Get-ZbxHost -Name 'web-01'
$null = New-ZbxItem -HostId $web.HostId -Name 'Agent ping' -Key 'agent.ping' -Type ZabbixActive -ValueType Unsigned -Delay '5s'
$null = New-ZbxItem -HostId $web.HostId -Name 'Agent version' -Key 'agent.version' -Type ZabbixActive -ValueType Character -Delay '5s'
$probe = New-ZbxItem -HostId $web.HostId -Name 'Cache probe' -Key 'app.probe' -Type Trapper -ValueType Unsigned -TrapperHosts '0.0.0.0/0,::/0'
$deadline = [DateTime]::UtcNow.AddSeconds(120)
do {
    if ([DateTime]::UtcNow -gt $deadline) { throw 'the server did not load web-01 in time' }
    $token = Get-Random -Minimum 1 -Maximum 1000000
    $null = Send-ZbxData -HostName 'web-01' -Key 'app.probe' -Value $token -Server 'zabbix.example:10051' -WarningAction SilentlyContinue
    Start-Sleep -Seconds 1
} until ((Get-ZbxItem -Id $probe.ItemId).LastValue -eq "$token")

#region Start an active agent for a host
# The agent asks the server's trapper which active items (type ZabbixActive) host web-01 has, answers the built-in
# keys (agent.ping, agent.version, agent.hostname, system.uname, and Zabbix's own keys such as vfs.fs.size and
# proc.num) and pushes the values, in the background of this runspace, until Stop-ZbxActiveAgent or the runspace
# closes. -Name is only the session's local name; -KeyRule limits the keys it answers, as on Start-ZbxPassiveAgent.
Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-01' -Server 'zabbix.example:10051'
Get-ZbxActiveAgent -Name 'web-agent' | Select-Object Name, Kind, Started
Stop-ZbxActiveAgent -Name 'web-agent'
#endregion

#region Wait longer for the server's first answer, or not at all
# The command returns once it has the server's first answer, waiting up to -Timeout (30 seconds by default) for a
# server it can't reach; past it the agent is stopped and the command fails with an OperationTimeout error. A refusal is
# an answer: for a host the server doesn't know yet the command returns with a warning, and the agent keeps asking.
# -NoWait returns as soon as the agent runs, and AgentStatus.LastConfigured shows when the item list arrives.
Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-01' -Server 'zabbix.example:10051' -Timeout '2m'
Stop-ZbxActiveAgent -Name 'web-agent'
$session = Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-01' -Server 'zabbix.example:10051' -NoWait -PassThru
$session.AgentStatus | Select-Object Name, StartedAt, LastConfigured
Stop-ZbxActiveAgent -Name 'web-agent'
#endregion

#region Take the settings of an installed agent
# -Path reads a zabbix_agentd.conf or zabbix_agent2.conf as Zabbix's agent does: ServerActive, Hostname, HostMetadata, the
# key rules and the TLS files. A parameter beside it wins over the file's setting: here the refresh interval.
Set-Content -Path './web-agent.conf' -Value 'ServerActive=zabbix.example:10051', 'Hostname=web-01', 'HostMetadata=Linux web'
Start-ZbxActiveAgent -Name 'web-agent' -Path './web-agent.conf' -RefreshInterval '30s'
Get-ZbxActiveAgent -Name 'web-agent' | Select-Object Name, Kind, Started
Stop-ZbxActiveAgent -Name 'web-agent'
Remove-Item -Path './web-agent.conf'
#endregion

#region Watch the values arrive on the server
# The agent re-asks for its items every -RefreshInterval (5 seconds by default) and sends each value when the item's
# own interval is due; the server then shows it as the item's LastValue.
Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-01' -Server 'zabbix.example:10051'
Start-Sleep -Seconds 10
Get-ZbxItem -Host 'web-01' | Where-Object Type -eq 'ZabbixActive' | Select-Object Key, LastValue
Stop-ZbxActiveAgent -Name 'web-agent'
#endregion

#region Answer a key of your own from the first check
# -Handler takes New-ZbxAgentHandler's bindings and puts them in the agent's table before it starts, so the first check
# of app.health is answered. A handler registered after the start can miss that check, which is then sent as not
# supported.
Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-01' -Server 'zabbix.example:10051' `
    -Handler (New-ZbxAgentHandler -KeyName 'app.health' -ScriptBlock { 'ok' })
Test-ZbxAgentItem -Key 'app.health' -Session 'web-agent' | Select-Object Key, Value, IsSupported
Stop-ZbxActiveAgent -Name 'web-agent'
#endregion

#region Start an agent with host metadata and its own cadence
# -HostMetadata is what auto-registration actions filter on; -RefreshInterval and -HeartbeatInterval take Zabbix's
# time suffixes ('30s', '2m'), seconds or a time span.
# -PassThru writes the session. -Server is Zabbix's ServerActive text: 'a;b' is one HA cluster, tried in turn; 'a,b'
# is two independent destinations, each sent every value. Quote it: PowerShell ends a command at a bare ';'.
Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-01' -Server 'zabbix.example:10051' -HostMetadata 'Linux web' `
    -RefreshInterval '30s' -HeartbeatInterval '2m' -PassThru |
    Select-Object Name, Kind, Started
Stop-ZbxActiveAgent -Name 'web-agent'
#endregion

#region Keep unsent values through an outage and a restart
# Values the server hasn't taken wait in memory by default, and end with the session. With -BufferMode Hybrid they move to
# files under -BufferPath while the server is away and when the session stops, and the next session of the same name sends
# them first; Disk writes each value to the files before it's sent.
Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-01' -Server 'zabbix.example:10051' -BufferMode Hybrid -BufferPath './agent-buffer'
Get-ZbxActiveAgent -Name 'web-agent' | Select-Object Name, Kind, @{ Name = 'Waiting'; Expression = { $_.AgentStatus.Stored } }
Stop-ZbxActiveAgent -Name 'web-agent'
Remove-Item -Path './agent-buffer' -Recurse
#endregion

#region Run an agent for the length of a script
# A script that pushes agent data while it does its own work, and always stops the agent, even on failure.
Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-01' -Server 'zabbix.example:10051'
try {
    Start-Sleep -Seconds 6
    $status = (Get-ZbxActiveAgent -Name 'web-agent').AgentStatus
    'Delivered {0} value(s), {1} rejected' -f $status.DeliveredCount, $status.RejectedCount
}
finally {
    Stop-ZbxActiveAgent -Name 'web-agent'
}
#endregion
