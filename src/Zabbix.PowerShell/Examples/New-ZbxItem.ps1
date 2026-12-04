# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
#region Create a trapper item on a host
# A trapper item receives values pushed with Send-ZbxData (Zabbix 8.0 takes them only from the addresses in the
# {$TRAPPER.ALLOWED_HOSTS} macro, 127.0.0.1 by default); -Host takes the host's name, its id or the host itself. The
# item is read back and written.
New-ZbxItem -Host 'web-01' -Name 'Queue length' -Key 'app.queue' -Type Trapper -ValueType Unsigned |
    Select-Object ItemId, Name, Key, Type, ValueType
#endregion

#region Create an agent item that polls every minute
# A polled agent item needs the host's agent interface (-InterfaceId) and an update interval (-Delay).
$h = Get-ZbxHost -Name 'web-01' -SelectInterfaces
New-ZbxItem -Host $h -InterfaceId $h.Interfaces[0].InterfaceId -Name 'Uptime' -Key 'system.uptime' `
    -Type Zabbix -ValueType Unsigned -Units 'uptime' -Delay '1m' |
    Select-Object Name, Key, Delay, Units
#endregion

#region Create an SSH item that signs in with a credential
# -Credential gives the SSH user name and password as one credential (Get-Credential prompts for one), instead of
# -UserName and -Password; the item runs -TypeParameters on the host over its interface.
$h = Get-ZbxHost -Name 'web-01' -SelectInterfaces
$credential = [pscredential]::new('monitor', (ConvertTo-SecureString 'Chang3-me-soon!' -AsPlainText -Force))
New-ZbxItem -Host $h -InterfaceId $h.Interfaces[0].InterfaceId -Name 'Uptime over SSH' -Key 'ssh.run[uptime]' `
    -Type Ssh -ValueType Text -TypeParameters 'uptime' -Delay '1h' -Credential $credential |
    Select-Object Name, Key, Type
#endregion

#region Add the same item to every host of a group, through the pipeline
# A piped host binds -Host by its HostId property, so each host gets its own item.
Get-ZbxHost -Group 'Linux servers' |
    New-ZbxItem -Name 'Deployments' -Key 'app.deployments' -Type Trapper -ValueType Unsigned |
    Select-Object HostId, Key
#endregion

#region Create a calculated item on a template
# -Template takes the template in place of -Host, by name, id or object (a piped template binds it by its TemplateId).
# -TypeParameters is the calculated item's formula; the item is inherited by every host the template is linked to.
New-ZbxItem -Template 'Web App' -Name 'Requests per minute' -Key 'app.requests.rate' -Type Calculated -ValueType Float `
        -TypeParameters 'avg(//app.requests,1m)' -Delay '1m' -Units 'rpm' |
    Select-Object ItemId, Key, TypeParameters
#endregion
