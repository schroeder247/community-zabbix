<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Cheat sheet

The same task three ways. `zabbix` is a `ZabbixClient`, `wire` a `ZabbixWireClient`, and the PowerShell commands use the
current connection.

## Connect

| Task | PowerShell | C# |
| --- | --- | --- |
| With an API token | `Connect-ZbxServer -Uri $url -ApiToken $token` | `new ZabbixClient(url, token)` |
| To a trapper | `Connect-ZbxServer … -Trapper zabbix.example:10051` | `new ZabbixWireClient("zabbix.example:10051")` |
| Close | `Disconnect-ZbxServer` | `await using`, or `DisposeAsync()` |

## Configuration

| Task | PowerShell | C# | API method |
| --- | --- | --- | --- |
| Read a host | `Get-ZbxHost -Name web-01` | `zabbix.Hosts.GetByNameAsync("web-01")` | `host.get` |
| Find hosts | `Get-ZbxHost -Name 'web-*'` | `zabbix.Hosts.Where(h => h.HostName.Like("web-*")).ToListAsync()` | `host.get` |
| Count hosts | `Get-ZbxHost -IncludeTotalCount -First 0` | `zabbix.Hosts.CountAsync()` | `host.get` |
| Create a host | `New-ZbxHost -Name web-01 -Group 'Web servers'` | `zabbix.Hosts.CreateAsync("web-01", [groupId])` | `host.create` |
| Change a host | `Set-ZbxHost -Name web-01 -Description 'web tier'` | `zabbix.Hosts.ByName("web-01").UpdateAsync(h => h.Description = "web tier")` | `host.update` |
| Delete a host | `Remove-ZbxHost -Name web-01` | `zabbix.Hosts.ByName("web-01").DeleteAsync()` | `host.delete` |
| Create a group | `New-ZbxHostGroup -Name 'Web servers'` | `zabbix.HostGroups.CreateAsync("Web servers")` | `hostgroup.create` |
| Add a tag | `Add-ZbxTag -Host web-01 -Name env -Value prod` | `UpdateAsync(h => h.Tags = [("env", "prod")])`, which replaces the list | `host.update` |
| Link a template | `Add-ZbxHostTemplate -Host web-01 -Template $name` | `h.Templates = [templateId]` in a create | `host.massadd` |
| Export | `Export-ZbxConfiguration -Template $name -Path ./t.yaml` | `zabbix.Configuration.ExportDocumentAsync(options)` | `configuration.export` |
| Call any method | `Invoke-ZbxApi -Method host.get -Body @{ limit = 1 }` | [Reach what the SDK doesn't name](../sdk/03-linq-queries.md#what-the-sdk-doesnt-name) | any |

## Values and problems

| Task | PowerShell | C# | Zabbix |
| --- | --- | --- | --- |
| Send a value | `Send-ZbxData -HostName web-01 -Key app.requests -Value 42` | `wire.SendAsync("web-01", requests, 42)` | `zabbix_sender` |
| Read an agent's item | `Get-ZbxAgentItem -Agent web-01 -Key agent.ping` | `wire.GetAgentItemAsync("web-01", "agent.ping")` | `zabbix_get` |
| Backfill with timestamps | `Send-ZbxHistory` | `zabbix.History.PushAsync(values)` | `history.push` |
| Read history | `Get-ZbxItem … \| Get-ZbxHistory` | `zabbix.Hosts.ByName("web-01").Items.ByKey(key).EnumerateHistoryAsync(from)` | `history.get` |
| Read trends | `Get-ZbxItem … \| Get-ZbxTrend` | `zabbix.Hosts.ByName("web-01").Items.ByKey(key).EnumerateTrendsAsync(TimeSpan.FromDays(30))` | `trend.get` |
| Watch values | `Start-ZbxWatch -Name cpu -Host web-01` | `zabbix.Hosts.ByName("web-01").Watch(plan)` | polls `history.get` |
| List problems | `Get-ZbxProblem -Severity High` | `zabbix.Problems.Where(p => p.Severity.In(ZabbixSeverity.High)).ToListAsync()` | `problem.get` |
| Acknowledge | `Confirm-ZbxProblem -Message 'on it'` | `AcknowledgeAsync(actions)` on a problem query | `event.acknowledge` |
| Server status | `Get-ZbxServerStatus` | `wire.GetStatusAsync()` | the frontend's own request |

## PowerShell habits worth having

| Switch | What it gives you |
| --- | --- |
| `-WhatIf` | A preview of any change |
| `-PassThru` | The changed object, from a `Set-` command, and the deleted object's id, from a `Remove-` command |
| `-Include Tags, Interfaces` | Related objects with each result |
| `-BatchSize 100` | Large changes split into calls |
| `-ErrorAction Stop` | A failed call ends the script |
| `-SortField HostName` | A sort on the server, by the object's property names |
| `-IncludeTotalCount -First 0` | The count alone, without reading the objects |
| `Get-Help <command> -Examples` | Worked examples, for every command |
