<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PowerShell recipes

Each recipe works on its own after you connect. Preview any change with `-WhatIf`.

```powershell
Import-Module Community.Zabbix
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken (Read-Host -AsSecureString 'API token')
```

**On this page:** [Hosts](#hosts) · [Templates](#templates) · [Maintenance](#maintenance) · [Problems](#problems) · [Values](#values) · [Configuration files](#configuration-files) · [Scheduled scripts](#scheduled-scripts)

## Hosts

### Create hosts from a CSV file

```powershell
@'
Name,Group
web-01,Web servers
web-02,Web servers
'@ | Set-Content ./hosts.csv

Import-Csv ./hosts.csv | New-ZbxHost -WhatIf
Import-Csv ./hosts.csv | New-ZbxHost | Select-Object HostId, HostName
```

The columns are parameter names. The host group must exist.

### Export every host with its tags

```powershell
Get-ZbxHost -Include Tags |
    Select-Object HostName, VisibleName, Status, @{ n = 'Tags'; e = { ($_.Tags | ForEach-Object { '{0}={1}' -f $_.Tag, $_.Value }) -join ', ' } } |
    Export-Csv ./hosts-report.csv
```

### Count a group's hosts, and list them sorted

```powershell
Get-ZbxHost -Group 'Web servers' -IncludeTotalCount -First 0
Get-ZbxHost -Group 'Web servers' -SortField HostName | Select-Object HostName, Description
```

`-First 0` leaves only the count. `-SortField` sorts on the server and takes the object's property names.

### Set a macro on a host

```powershell
New-ZbxUserMacro -Host 'web-01' -Macro 'app.port' -Value 8080
Get-ZbxUserMacro -Host 'web-01' -Name 'APP.*' | Select-Object Macro, Value
```

A bare name becomes the macro: `app.port` is stored as `{$APP.PORT}`.

### Tag a set of hosts and keep their other tags

```powershell
Add-ZbxTag -Host 'web-01', 'web-02' -Name 'team' -Value 'platform'
```

### Delete temporary hosts, one call each

```powershell
Get-ZbxHost -Name 'tmp-*' | Remove-ZbxHost -WhatIf
Get-ZbxHost -Name 'tmp-*' | Remove-ZbxHost -BatchSize 1 -Confirm:$false -PassThru | Export-Csv ./removed-hosts.csv
```

`-PassThru` writes the id of each host it deleted, here to a file for the record.

> [!CAUTION]
> Deleting a host deletes its items and history. Read the `-WhatIf` output before you run the second line.

More: [Manage objects](../powershell/03-manage-objects.md)

## Templates

### Link a template, then unlink it

```powershell
Add-ZbxHostTemplate -Host 'web-01' -Template 'Linux by Zabbix agent active'
Set-ZbxHost -Name 'web-01' -UnlinkTemplate 'Linux by Zabbix agent active'
```

Unlinking keeps the items the template created. Add `-Clear` to delete them as well.

## Maintenance

### Put a host group in maintenance for two hours

```powershell
$start = Get-Date
$window = New-ZbxMaintenanceTimePeriod -TimePeriodType Onetime -StartDate $start -Period 2h
New-ZbxMaintenance -Name 'Patch web tier' -Group 'Web servers' -ActiveSince $start -ActiveTill $start.AddHours(2) -TimePeriod $window
```

### End it early

```powershell
Get-ZbxMaintenance -Name 'Patch web tier' | Remove-ZbxMaintenance -Confirm:$false
```

More: [Administration tasks](../powershell/04-admin-tasks.md)

## Problems

### List and acknowledge severe problems

```powershell
Get-ZbxProblem -Severity High, Disaster | Select-Object EventId, Name, Severity, Time
Get-ZbxProblem -Severity High, Disaster | Confirm-ZbxProblem -Message 'Looking into it'
```

### Open an object in the frontend

```powershell
Get-ZbxHost -Name 'web-01' | Show-ZbxPage
```

## Values

### Send several values at once

```powershell
@(
    [pscustomobject]@{ Host = 'web-01'; Key = 'app.requests'; Value = 12 }
    [pscustomobject]@{ Host = 'web-01'; Key = 'app.status'; Value = 'ok' }
) | Send-ZbxData -Server 'zabbix.example:10051'
```

With `-Server`, you don't need to connect first. Check `Failed` in the result.

### Read the last hour of an item

```powershell
Get-ZbxItem -Host 'web-01' -Key 'app.requests' |
    Get-ZbxHistory -From (Get-Date).AddHours(-1) -SortField Clock -SortOrder Ascending
```

### Watch new values as they arrive

```powershell
$watch = Start-ZbxWatch -Name requests -Host 'web-01' -Key 'app.requests' -Interval '30s'
Receive-Job $watch -Wait | Select-Object -First 5
Stop-Job $watch; Remove-Job $watch
```

The watch writes the item's latest value at once, then each new value as the item collects it. `Receive-Job -Wait` waits until five
values have arrived, so use it on an item that is collecting, and press Ctrl+C to stop waiting. A watch on a host or a key that matches no
item starts all the same and writes nothing.

More: [Send, read and watch values](../powershell/05-values.md)

## Configuration files

### Keep a template in source control, and find drift

```powershell
$rules = @{ Templates = @{ UpdateExisting = $true } }
Export-ZbxConfiguration -Template 'Linux by Zabbix agent' -Path ./linux.yaml
Compare-ZbxConfiguration -Path ./linux.yaml -Rules $rules
Import-ZbxConfiguration -Path ./linux.yaml -Rules $rules -WhatIf
```

An empty comparison means the server matches the file.

## Scheduled scripts

### Connect without a prompt, retry, and fail with an exit code

```powershell
$ErrorActionPreference = 'Stop'
$token = Get-Secret -Name ZabbixApiToken           # Microsoft.PowerShell.SecretManagement returns a SecureString
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -MaximumRetryCount 3 -RetryIntervalSec 5
try {
    Get-ZbxHost -Group 'Web servers' | Set-ZbxHost -Description "Checked $(Get-Date -Format u)"
}
catch {
    Write-Error "$($_.FullyQualifiedErrorId): $($_.Exception.Message)" -ErrorAction Continue
    exit 1
}
finally {
    Disconnect-ZbxServer
}
```

### Work on many hosts in parallel

```powershell
$zbx = Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -PassThru
Get-ZbxHost -Name 'web-*' | ForEach-Object -Parallel {
    [pscustomobject]@{ Host = $_.HostName; Items = [ulong](Get-ZbxItem -Host $_ -IncludeTotalCount -First 0 -Connection $using:zbx) }
} -ThrottleLimit 4
```

Each parallel branch starts without a connection, so pass yours in with `$using:`.

More: [Automation](../powershell/08-automation.md)
