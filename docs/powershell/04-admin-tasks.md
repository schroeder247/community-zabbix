<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 4. Administration tasks

**The PowerShell path** · Chapter 4 of 8 · Before this: [3. Manage objects](03-manage-objects.md)

## Why it's included

Beyond creating and changing objects, a Zabbix administrator repeats a set of tasks: maintenance windows before a
change, acknowledging problems, unblocking users, linking and unlinking templates, and keeping configuration in source
control. Each has a command of its own, so a script states the task rather than the API calls behind it, and every
command that changes something supports `-WhatIf`. For the rest of the API, `Invoke-ZbxApi` calls any method.

## What it can do

| Task | Where |
| --- | --- |
| Find the command for an administration task | [Commands for administration](#commands-for-administration) |
| Schedule maintenance | [Schedule maintenance](#schedule-maintenance) |
| Read and acknowledge problems | [Work with problems](#work-with-problems) |
| Link, unlink and clear templates | [Link and unlink templates](#link-and-unlink-templates) |
| Unblock users and reset their second factor | [Manage users](#manage-users) |
| Keep configuration in files, detect drift and import it | [Keep configuration in files](#keep-configuration-in-files) |
| Call an API method that has no command | [Call any API method](#call-any-api-method) |

## Commands for administration

`Invoke-ZbxApi` calls any method. A `.get` passes without the confirmation gate, and every other method is gated as a change. The API's other methods,
and the tasks a server administrator scripts, have commands of their own:

| Area | Commands |
| --- | --- |
| Hosts and templates | `Add-` and `Remove-ZbxHostGroupMember`, `Add-` and `Remove-ZbxHostTemplate` (link and unlink), `Remove-ZbxTag` (one tag, the others kept), `Enable-ZbxHost`, `Copy-ZbxHost` and `Copy-ZbxTemplate` (one source to another name), `Copy-ZbxItem` (onto other hosts), `Wait-ZbxHost` (until a host exists) |
| Problems and checks | `Confirm-ZbxProblem` (acknowledge, with a message, a severity, suppression, or closing), `Invoke-ZbxCheckNow`, `Invoke-ZbxScript` (on a host or for an event), `Test-ZbxExpression`, `Clear-ZbxHistory` |
| Server settings | `Get-` and `Set-ZbxSetting`, `Get-` and `Set-ZbxAuthentication`, `Get-` and `Set-ZbxAutoregistration`, `Get-` and `Set-ZbxHousekeeping` |
| Users and permissions | `Unblock-ZbxUser`, `Reset-ZbxUserTotp`, `Invoke-ZbxUserProvision`, `Test-ZbxUserDirectory`, `Invoke-ZbxHostGroupPropagation`, `Invoke-ZbxTemplateGroupPropagation` |
| The server and its proxies | `Get-ZbxHANode`, `Get-ZbxTask` and `New-ZbxTask`, `Invoke-ZbxDiagnostic`, `Sync-ZbxProxyConfig`, `Resolve-ZbxTrapperEndpoint` (the trapper a host's values go to), `Test-ZbxMediaType` |
| Parts of other objects | `New-ZbxNetworkDiscoveryCheck` (a check for a discovery rule), `Publish-ZbxDashboard` (a dashboard from a document), `Get-ZbxGraphItem`, `Get-ZbxSli` |

## Schedule maintenance

A maintenance window stops alerts for its hosts while you work on them, and keeps collecting data unless you say
otherwise. `New-ZbxMaintenanceTimePeriod` builds the window, and `New-ZbxMaintenance` applies it to groups or hosts:

```powershell
$start = Get-Date
$window = New-ZbxMaintenanceTimePeriod -TimePeriodType Onetime -StartDate $start -Period 2h
New-ZbxMaintenance -Name 'Patch web tier' -Group 'Web servers' -ActiveSince $start -ActiveTill $start.AddHours(2) -TimePeriod $window
Get-ZbxMaintenance -Name 'Patch web tier' | Remove-ZbxMaintenance -Confirm:$false      # end it early
```

`-ActiveSince` and `-ActiveTill` bound the maintenance, and the period inside it is a length. `-MaintenanceType Nodata`
stops data collection as well.

## Work with problems

```powershell
Get-ZbxProblem -Severity High, Disaster | Select-Object EventId, Name, Severity, Time
Get-ZbxProblem -Severity High, Disaster | Confirm-ZbxProblem -Message 'Looking into it'
```

`Confirm-ZbxProblem` acknowledges, and with its other parameters adds a message, changes the severity, suppresses or
closes the problem. It takes problems or events from the pipeline, in batches, as [chapter 3](03-manage-objects.md#change-many-objects-in-batches)
describes. `Show-ZbxPage` opens a problem's page.

## Link and unlink templates

```powershell
Add-ZbxHostTemplate -Host 'web-01', 'web-02' -Template 'Linux by Zabbix agent active'
Set-ZbxHost -Name 'web-01' -UnlinkTemplate 'Linux by Zabbix agent active'          # unlink, keep the items it created
Set-ZbxHost -Name 'web-02' -UnlinkTemplate 'Linux by Zabbix agent active' -Clear -Confirm:$false   # unlink and delete what it created
```

`-UnlinkTemplate` detaches a template and keeps the entities it brought, now owned by the host. `-Clear` appears only
beside `-UnlinkTemplate`, and deletes those entities as well, so it asks for confirmation first, as a `Remove-` does:
`-Confirm:$false` skips the question. `Set-ZbxTemplate` takes the same two parameters for a
template's own linked templates.

## Manage users

```powershell
Unblock-ZbxUser -Name 'jdoe'                    # after too many failed logins
Reset-ZbxUserTotp -Name 'jdoe'                  # the user enrols their authenticator again
Get-ZbxUser -Name 'contractor-*' | Set-ZbxUser -AutoLogout 15m -PassThru     # sign them out after 15 idle minutes
```

## Keep configuration in files

`Export-ZbxConfiguration` writes hosts, templates and other configuration to a JSON, YAML or XML file, chosen by the
file's extension. `Test-ZbxConfiguration` checks a file, `Compare-ZbxConfiguration` shows what an import would change,
and `Import-ZbxConfiguration` applies it. Keep the files in source control and review a change as a diff before you
import it.

```powershell
Export-ZbxConfiguration -Template 'Linux by Zabbix agent' -Path ./linux.yaml
Test-ZbxConfiguration ./linux.yaml
Compare-ZbxConfiguration -Path ./linux.yaml -Rules @{ Templates = @{ UpdateExisting = $true } }
Copy-ZbxHost -Name 'web-01' -NewName 'web-03'                  # export, rename and import in one command
```

## Call any API method

`Invoke-ZbxApi` calls any method by name, with a hashtable body. A `.get` runs without the confirmation gate, and every
other method is gated as a change, so `-WhatIf` works here too.

```powershell
Invoke-ZbxApi -Method host.get -Body @{ output = 'hostid'; limit = 1 }
Invoke-ZbxApi -Method usermacro.createglobal -Body @{ macro = '{$ENV}'; value = 'prod' } -WhatIf
```

## Try it

**Exercise 4.1: Put the lab in maintenance.** Put the *Lab* group in maintenance for the next hour, and keep collecting its data.

<details>
<summary>Solution</summary>

```powershell
$start = Get-Date
$window = New-ZbxMaintenanceTimePeriod -TimePeriodType Onetime -StartDate $start -Period 1h
New-ZbxMaintenance -Name 'Lab work' -Group 'Lab' -ActiveSince $start -ActiveTill $start.AddHours(1) -TimePeriod $window |
    Select-Object MaintenanceId, Name, MaintenanceType, ActiveSince, ActiveTill
```

`-ActiveSince` and `-ActiveTill` bound the maintenance, and the period inside it is a length. Data is still collected unless you pass
`-MaintenanceType Nodata`.

</details>

**Exercise 4.2: Acknowledge the severe problems.** List the open problems of severity High or Disaster, and acknowledge them with a
message. Preview it first.

<details>
<summary>Solution</summary>

```powershell
Get-ZbxProblem -Severity High, Disaster | Select-Object EventId, Name, Severity, Time
Get-ZbxProblem -Severity High, Disaster | Confirm-ZbxProblem -Message 'Looking into it' -WhatIf
Get-ZbxProblem -Severity High, Disaster | Confirm-ZbxProblem -Message 'Looking into it'
```

A lab server may have no severe problems. Leave out `-Severity` to see them all.

</details>

**Exercise 4.3: Keep a template in a file, and catch drift.** Create a template, export it to a file, change it by hand, and find the
change. Then put the file's version back.

<details>
<summary>Solution</summary>

```powershell
New-ZbxTemplate -Name 'Lab app' -Group 'Templates' -Description 'Kept in lab-app.yaml'
Export-ZbxConfiguration -Template 'Lab app' -Path ./lab-app.yaml
Test-ZbxConfiguration ./lab-app.yaml

Set-ZbxTemplate -Name 'Lab app' -Description 'changed by hand'
$rules = @{ Templates = @{ UpdateExisting = $true } }
$drift = Compare-ZbxConfiguration -Path ./lab-app.yaml -Rules $rules
$drift.templates.updated | ForEach-Object { '{0}: "{1}" on the server, "{2}" in the file' -f $_.before.template, $_.before.description, $_.after.description }

Import-ZbxConfiguration -Path ./lab-app.yaml -Rules $rules -WhatIf
Import-ZbxConfiguration -Path ./lab-app.yaml -Rules $rules
```

The file's extension names its format. An empty comparison means the server matches the file for the kinds of object the rules
cover. Keep such files in source control, and review a change as a diff before you import it.

</details>

## Check yourself

- You can put a group in maintenance and take it out again.
- You can unlink a template with or without the entities it created, and say which you chose.
- Your configuration lives in files you can review, and you can tell when the server has drifted from them.
- You can call any API method, with or without a command for it.

## Next

[5. Send, read and watch values](05-values.md): move monitoring data in and out of Zabbix.
