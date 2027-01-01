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
| Report SLA compliance (`Get-ZbxSli`) | [PowerShell recipes](https://github.com/schroeder247/community-zabbix/wiki/PowerShell-recipes#report-sla-compliance) |
| Set up least-privilege roles, tag filters, and expiring tokens | [Least-privilege automation](../guides/least-privilege-automation.md) |
| Cut alert noise with event correlation, actions, and webhooks | [Alert noise and correlation](../guides/alert-noise-and-correlation.md) |

## Start here

Connect as in [chapter 2](02-connect-and-read.md#start-here). The samples in this chapter work on a host group, two hosts and a
user, which this block creates. [Clean up](#clean-up) removes them again.

```powershell
$lessonGroup = New-ZbxHostGroup -Name 'Web servers' -ErrorAction Stop
$lessonHosts = 'web-01', 'web-02' | ForEach-Object { New-ZbxHost -Name $_ -Group $lessonGroup -ErrorAction Stop }
$lessonHosts | Select-Object HostId, HostName
$password = Read-Host -AsSecureString 'A password for jdoe'
$lessonUser = New-ZbxUser -UserName 'jdoe' -Password $password -Role 'User role' -UserGroup 'Guests' -ErrorAction Stop
$lessonUser | Select-Object UserId, UserName
```

```text
HostId HostName
------ --------
10785  web-01
10786  web-02

UserId UserName
------ --------
7      jdoe
```

The server refuses a password shorter than its password policy allows, eight characters by default.

## Commands for administration

`Invoke-ZbxApi` calls any method. A `.get` passes without the confirmation gate, and every other method is gated as a change.
The API's other methods, and the tasks a server administrator scripts, have commands of their own:

| Area | Commands |
| --- | --- |
| Hosts and templates | `Add-` and `Remove-ZbxHostGroupMember`, `Add-` and `Remove-ZbxHostTemplate` (link and unlink), `Add-` and `Remove-ZbxTag` (one tag, the others kept, on any object with tags), `Enable-ZbxHost`, `Copy-ZbxHost` and `Copy-ZbxTemplate` (one source to another name), `Copy-ZbxItem` (onto other hosts), `Wait-ZbxHost` (until a host exists) |
| Problems and checks | `Confirm-ZbxProblem` (acknowledge, with a message, a severity, suppression, or closing), `Invoke-ZbxCheckNow`, `Invoke-ZbxScript` (on a host or for an event), `Test-ZbxExpression`, `Clear-ZbxHistory` |
| Server settings | `Get-` and `Set-ZbxSetting`, `Get-` and `Set-ZbxAuthentication`, `Get-` and `Set-ZbxAutoregistration`, `Get-` and `Set-ZbxHousekeeping` |
| Users and permissions | `Unblock-ZbxUser`, `Reset-ZbxUserTotp`, `Invoke-ZbxUserProvision`, `Test-ZbxUserDirectory`, `Invoke-ZbxHostGroupPropagation`, `Invoke-ZbxTemplateGroupPropagation` |
| The server and its proxies | `Get-ZbxHANode`, `Get-ZbxTask`, `Invoke-ZbxDiagnostic` (of the server, or of a proxy with `-Proxy`), `Sync-ZbxProxyConfig`, `Resolve-ZbxTrapperEndpoint` (the trapper a host's values go to), `Test-ZbxMediaType` |
| Parts of other objects | `New-ZbxNetworkDiscoveryCheck` (a check for a discovery rule), `Publish-ZbxDashboard` (a dashboard from a document), `Get-ZbxGraphItem`, `Get-ZbxSli` |

## Schedule maintenance

A maintenance window stops alerts for its hosts while you work on them, and keeps collecting data unless you say
otherwise. `New-ZbxMaintenanceTimePeriod` builds the window, and `New-ZbxMaintenance` applies it to groups or hosts:

```powershell
$start = Get-Date
$window = New-ZbxMaintenanceTimePeriod -TimePeriodType OneTime -StartDate $start -Period 2h
New-ZbxMaintenance -Name 'Patch web tier' -Group 'Web servers' -ActiveSince $start -ActiveTill $start.AddHours(2) -TimePeriod $window
Get-ZbxMaintenance -Name 'Patch web tier' | Remove-ZbxMaintenance -Confirm:$false      # end it early
```

`New-ZbxMaintenance` writes the maintenance it created, and the removal writes nothing:

```text
Name           MaintenanceType ActiveSince         ActiveTill          Description
----           --------------- -----------         ----------          -----------
Patch web tier Normal          12/21/2026 22:04:00 12/22/2026 00:04:00
```

`-ActiveSince` and `-ActiveTill` bound the maintenance, and the period inside it is a length. `-MaintenanceType Nodata`
stops data collection as well.

## Work with problems

```powershell
Get-ZbxProblem -Severity High, Disaster | Select-Object EventId, Name, Severity, Time
Get-ZbxProblem -Severity High, Disaster | Confirm-ZbxProblem -Message 'Looking into it'
```

A lab server may have no problem that severe, and then both lines print nothing. Without `-Severity`, the first line lists every open
problem:

```text
EventId Name                                          Severity Time
------- ----                                          -------- ----
23      Linux: Zabbix agent is not available (for 3m)  Average 12/21/2026 21:09:26
```

`Confirm-ZbxProblem` acknowledges, and with its other parameters adds a message, changes the severity, suppresses or closes the
problem. It takes problems or events from the pipeline, in batches, as [chapter
3](03-manage-objects.md#change-many-objects-in-batches) describes. `Show-ZbxPage` opens a problem's page.

## Link and unlink templates

```powershell
Add-ZbxHostTemplate -Host 'web-01', 'web-02' -Template 'Linux by Zabbix agent active'
Set-ZbxHost -Name 'web-01' -UnlinkTemplate 'Linux by Zabbix agent active'          # unlink, keep the items it created
Set-ZbxHost -Name 'web-02' -UnlinkTemplate 'Linux by Zabbix agent active' -Clear -Confirm:$false   # unlink and delete what it created
Get-ZbxHost -Name 'web-*' | ForEach-Object { [pscustomobject]@{ HostName = $_.HostName; Items = @(Get-ZbxItem -HostId $_.HostId).Count } }
```

The three changes print nothing. The last line counts what each host kept:

```text
HostName Items
-------- -----
web-01      43
web-02       0
```

`-UnlinkTemplate` detaches a template and keeps the entities it brought, now owned by the host. `-Clear` appears only
beside `-UnlinkTemplate`, and deletes those entities as well, so it asks for confirmation first, as a `Remove-` does:
`-Confirm:$false` skips the question. `Set-ZbxTemplate` takes the same two parameters for a
template's own linked templates.

## Manage users

```powershell
Unblock-ZbxUser -Name 'jdoe'                    # after too many failed logins
Reset-ZbxUserTotp -Name 'jdoe'                  # the user enrols their authenticator again
$lessonUser | Set-ZbxUser -AutoLogout 15m -PassThru | Select-Object UserName, AutoLogout   # sign out after 15 idle minutes
```

```text
UserName AutoLogout
-------- ----------
jdoe     15m
```

`Unblock-ZbxUser` and `Reset-ZbxUserTotp` print nothing, and neither minds a user who isn't blocked or has no authenticator enrolled.

## Keep configuration in files

`Export-ZbxConfiguration` writes hosts, templates and other configuration to a JSON, YAML or XML file, chosen by the
file's extension. `Test-ZbxConfiguration` checks a file, `Compare-ZbxConfiguration` shows what an import would change,
and `Import-ZbxConfiguration` applies it. Keep the files in source control and review a change as a diff before you
import it.

```powershell
Export-ZbxConfiguration -Template 'Linux by Zabbix agent' -Path ./linux.yaml
Test-ZbxConfiguration ./linux.yaml
Compare-ZbxConfiguration -Path ./linux.yaml -Rules (New-ZbxImportRule -UpdateExisting Templates)
$copyName = 'web-03-' + [guid]::NewGuid().ToString('N')
$lessonHosts += Copy-ZbxHost -Id $lessonHosts[0].HostId -NewName $copyName -PassThru -ErrorAction Stop
```

```text
IsValid Source               Format PlaintextSecretCount Issues
------- ------               ------ -------------------- ------
True    /home/you/linux.yaml yaml   0                    0
```

`Test-ZbxConfiguration` writes the one row above. The export prints nothing, and so does the comparison when the server
matches the file. `Copy-ZbxHost` exports, renames and imports the first host. Give the copy a fresh name because
`-PassThru` reads back the host by name, even if it already existed. Keep that object in `$lessonHosts` for cleanup.
`Get-ZbxHost -Name $copyName` shows the copy.

`-Rules` says, for each kind of object, whether an import creates what's missing, updates what exists and deletes what the file
leaves out. Without `-Rules`, `Import-ZbxConfiguration` and `Compare-ZbxConfiguration` create and update every kind and delete
nothing, as the SDK's `ImportDocumentAsync(document)` does, so `Import-ZbxConfiguration -Path ./linux.yaml` is the whole command.

## Call any API method

`Invoke-ZbxApi` calls any method by name, with a hashtable body. A `.get` runs without the confirmation gate, and every
other method is gated as a change, so `-WhatIf` works here too.

```powershell
Invoke-ZbxApi -Method host.get -Body @{ output = 'hostid'; limit = 1 }
Invoke-ZbxApi -Method usermacro.createglobal -Body @{ macro = '{$ENV}'; value = 'prod' } -WhatIf
```

```text
hostid
------
10084

What if: Performing the operation "Invoke API method" on target "Zabbix API method 'usermacro.createglobal'".
```

The result is the API's own JSON as objects, with the API's field names: `hostid` here, where `Get-ZbxHost` has `HostId`.

## Try it

**Exercise 4.1: Put the lab in maintenance.** Put the *Lab* group in maintenance for the next hour, and keep collecting its data.

<details>
<summary>Solution</summary>

```powershell
$start = Get-Date
$window = New-ZbxMaintenanceTimePeriod -TimePeriodType OneTime -StartDate $start -Period 1h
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
$rules = New-ZbxImportRule -UpdateExisting Templates
$drift = Compare-ZbxConfiguration -Path ./lab-app.yaml -Rules $rules
$drift.templates.updated | ForEach-Object { '{0}: "{1}" on the server, "{2}" in the file' -f $_.before.template, $_.before.description, $_.after.description }

Import-ZbxConfiguration -Path ./lab-app.yaml -Rules $rules -WhatIf
Import-ZbxConfiguration -Path ./lab-app.yaml -Rules $rules
```

The file's extension names its format. An empty comparison means the server matches the file for the kinds of object the rules
cover. Keep such files in source control, and review a change as a diff before you import it.

</details>

## Clean up

The exercises' *Lab* objects stay for chapter 5. Remove what the chapter's own samples created, and the file:

```powershell
Remove-ZbxUser -Id $lessonUser.UserId -Confirm:$false
Remove-ZbxHost -Id $lessonHosts.HostId -Confirm:$false
Remove-ZbxHostGroup -Id $lessonGroup.GroupId -Confirm:$false
Remove-Item ./linux.yaml
```

If you also want to remove what exercises 4.1 and 4.3 created:

```powershell
Get-ZbxMaintenance -Name 'Lab work' | Remove-ZbxMaintenance -Confirm:$false
Get-ZbxTemplate -Name 'Lab app' | Remove-ZbxTemplate -Confirm:$false
Remove-Item ./lab-app.yaml
```

## Check yourself

- You can put a group in maintenance and take it out again.
- You can unlink a template with or without the entities it created, and say which you chose.
- Your configuration lives in files you can review, and you can tell when the server has drifted from them.
- You can call any API method, with or without a command for it.

**Scenario check 1:** You unlink a template from a production host and discover its items and historical data are still present. What parameter did you omit, and when is keeping them safer?

<details>
<summary>Answer</summary>

You omitted `-Clear` alongside `-UnlinkTemplate`. Keeping the items preserves their history and triggers when you plan to manage them directly or link a replacement template; add `-Clear` only when you want the template's items and history deleted.

</details>

**Scenario check 2:** Before running `Import-ZbxConfiguration` with rules built by `New-ZbxImportRule -DeleteMissing Items, Triggers`, which command should you run first?

<details>
<summary>Answer</summary>

Run `Compare-ZbxConfiguration` with the same `-Rules`. Check which items and triggers would be removed from the objects being imported. Repeat the comparison if the file, rules or server state changes.

</details>

## Next

[5. Send, read and watch values](05-values.md): move monitoring data in and out of Zabbix.
