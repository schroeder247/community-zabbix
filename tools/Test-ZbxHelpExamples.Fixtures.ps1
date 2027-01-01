# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# The example objects: the fixtures every help example may assume. tools/Test-ZbxHelpExamples.ps1 runs the first
# region, under the run's prefixed names, in a connected runspace before each example file, and checks once per run
# that the second region removes everything the first one created. It is a script of its own, not text inside the
# harness, so the static binding that holds the help examples to real commands and parameters
# (HelpTests.The_live_examples_harness_binds_to_real_commands_and_parameters) holds these lines too.
#
# The help shows both regions to its readers, so that an example copied from a page can be made to work: the
# reference index prints them (docs/reference/Community.Zabbix/README.md, "Example objects"; Zabbix.PowerShell.HelpGen's
# ExampleObjects reads this file at build), and about_Community.Zabbix_Examples carries the same text for Get-Help
# (HelpTests.The_examples_topic_shows_the_example_objects_script holds the two together). Each command page names the
# objects its examples use, by the first -Name, -Host or -Macro each New- command here is given.

#region Create the example objects
# Two host groups, a template in its group, the hosts web-01 and db-01, two trapper items, a trigger and two macros on
# web-01, a user group and two discovery rules. The trapper items accept values from any sender. A new Zabbix server
# comes with the host group Linux servers: it is created only where it is missing, and $linuxServers remembers that.
$linuxServers = if (-not (Get-ZbxHostGroup -Name 'Linux servers' -ErrorAction Ignore)) { New-ZbxHostGroup -Name 'Linux servers' }
$null = New-ZbxHostGroup -Name 'Web servers'
$null = New-ZbxTemplateGroup -Name 'Templates/Web'
$null = New-ZbxTemplate -Host 'Web App' -Group 'Templates/Web'
$h = New-ZbxHost -Host 'web-01' -Group 'Linux servers', 'Web servers' -InterfaceType Agent -InterfaceIP '127.0.0.1' -Tag @{ env = 'prod' }
$null = New-ZbxHost -Host 'db-01' -Group 'Linux servers' -InterfaceType Agent -InterfaceIP '127.0.0.2'
$null = New-ZbxItem -HostId $h.HostId -Name 'Requests' -Key 'app.requests' -Type Trapper -ValueType Unsigned -TrapperHosts '0.0.0.0/0,::/0'
$null = New-ZbxItem -HostId $h.HostId -Name 'Status' -Key 'app.status' -Type Trapper -ValueType Text -TrapperHosts '0.0.0.0/0,::/0'
$null = New-ZbxTrigger -Name 'Too many requests on web-01' -Expression 'last(/web-01/app.requests)>100' -Severity High
$null = New-ZbxUserMacro -HostId $h.HostId -Macro '{$APP.PORT}' -Value '8080'
$null = New-ZbxUserMacro -HostId $h.HostId -Macro '{$TRAPPER.ALLOWED_HOSTS}' -Value '0.0.0.0/0,::/0'
$null = New-ZbxUserGroup -Name 'Operators'
$null = Get-ZbxHost -Name 'web-01' | New-ZbxDiscoveryRule -Name 'Virtual machines' -Key 'vm.discovery' -Type ZabbixActive -Delay '1h'
$null = Get-ZbxHost -Name 'web-01' | New-ZbxDiscoveryRule -Name 'Database instances' -Key 'db.instances.discovery' -Type ZabbixActive -Delay '1h'
#endregion

#region Remove the example objects
# The items, the trigger, the macros and the discovery rules go with their host.
Remove-ZbxHost -Name 'web-01', 'db-01' -Confirm:$false
Remove-ZbxTemplate -Name 'Web App' -Confirm:$false
Remove-ZbxHostGroup -Name 'Web servers' -Confirm:$false
# Linux servers goes only when the script above created it, in this session: a group the server came with stays.
if ($linuxServers) { Remove-ZbxHostGroup -Name 'Linux servers' -Confirm:$false }
Remove-ZbxTemplateGroup -Name 'Templates/Web' -Confirm:$false
Remove-ZbxUserGroup -Name 'Operators' -Confirm:$false
#endregion
