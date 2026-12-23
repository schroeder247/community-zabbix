<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# WindowsHostDiscovery

A Windows service that keeps Zabbix's hosts in step with Active Directory. Each computer that joins the domain gets a host, in a
group named after its organizational unit. The host follows the computer when it's renamed, moved, disabled or enabled, and is
disabled when the computer's account is gone. It starts at `builder.AddZabbixClient`, and uses `Hosts.CreateAsync`,
`Hosts.UpdateAsync` and `HostInterfaces.UpdateAsync` with a batch size and a failure policy.

[Keep hosts in step with Active Directory](../../docs/guides/active-directory-hosts.md) explains how it decides and why.

| File | What it does |
| --- | --- |
| `ActiveDirectory.cs` | Asks the domain what changed, with the DirSync control |
| `ComputerDirectory.cs` | Remembers the computers between reads, and reads them from a file for a trial |
| `HostPlan.cs` | Compares computers and hosts: all the rules, and no network |
| `HostSync.cs` | Carries the plan out through the API |
| `DiscoveryService.cs` | The loop |
| `ApiTokenFile.cs`, `Install-Service.ps1` | The encrypted token, and the service's account, folder and event source |

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- To try it, on any system: the [lab server](../../docs/start/lab.md), with `ZABBIX_API_TOKEN` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.
- To install it: a Windows machine that is a member of the domain, an administrator's PowerShell 7, and a token whose user may
  create hosts and host groups.

## Run it

```bash
export Zabbix__Client__ApiToken="$ZABBIX_API_TOKEN"
dotnet run --project samples/WindowsHostDiscovery
```

In PowerShell the first line is `$env:Zabbix__Client__ApiToken = $env:ZABBIX_API_TOKEN`.

`dotnet run` starts the program in the Development environment, where the computers come from `computers.json` in place of a domain.
Leave it running and edit that file: change a name, set `isEnabled` to `false`, or delete a computer. Within two seconds of
saving, the host follows. Ctrl+C stops the program.

## Expected output

```text
info: WindowsHostDiscovery.DiscoveryService[120]
      Read 3 computer(s)
info: WindowsHostDiscovery.HostSync[100]
      Created SAMPLE-WEB-01
info: WindowsHostDiscovery.HostSync[100]
      Created SAMPLE-SQL-01
```

The third computer, `SAMPLE-PC-01`, gets no host, because it isn't in the unit `appsettings.json` names. After `SAMPLE-WEB-01` is
renamed and `SAMPLE-SQL-01` disabled in the file:

```text
info: WindowsHostDiscovery.HostSync[101]
      Updated SAMPLE-WEB-01: name SAMPLE-WEB-02
info: WindowsHostDiscovery.HostSync[101]
      Updated SAMPLE-SQL-01: disabled, tag ad.disabled=account disabled
```

## Install the service

1. Publish it to a folder that only administrators can write to:

   ```powershell
   dotnet publish samples/WindowsHostDiscovery --configuration Release --output "$env:ProgramFiles\WindowsHostDiscovery"
   ```

2. In that folder's `appsettings.json`, set `Zabbix:Client:Endpoint` to your frontend, over HTTPS, and
   `Discovery:OrganizationalUnits` to the units whose computers you monitor. `DryRun` is `true` in the file: leave it for now.

3. Install the service, give it the token, and start it:

   ```powershell
   cd "$env:ProgramFiles\WindowsHostDiscovery"
   .\Install-Service.ps1
   Read-Host -MaskInput 'API token' | .\WindowsHostDiscovery.exe --set-token
   Start-Service WindowsHostDiscovery
   ```

4. Read what it would do. When that is right, set `DryRun` to `false` and restart the service:

   ```powershell
   Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'WindowsHostDiscovery' } | Format-List TimeCreated, Id, Message
   Restart-Service WindowsHostDiscovery
   ```

| `Discovery` setting | Default | What it sets |
| --- | --- | --- |
| `Domain`, `Port` | The machine's own domain, 389 | Which directory to read |
| `OrganizationalUnits` | The whole domain | The units whose computers become hosts, by distinguished name |
| `PollInterval` | 1 minute | How often to ask what changed |
| `FullReadInterval` | 1 hour | How often to read every computer, which finds the deleted ones |
| `RootGroup` | `Active Directory` | The host group above the units' groups |
| `Templates` | None | The templates a new host gets, by name |
| `MaxMissing` | 20 | The most hosts to disable in one pass because their computers are gone |
| `DryRun` | `false` | Whether to log the changes and make none |

| Event | Level | Meaning |
| --- | --- | --- |
| 100, 101 | Information | A host was created, or updated |
| 102 | Warning | Zabbix refused a host, with the reason |
| 103 | Error | More computers are missing than `MaxMissing` allows, so no host was disabled |
| 104, 105 | Information | What a dry run would create, or update |
| 110 | Warning | The domain controller asked for a full read |
| 120 | Information | Every computer was read |
| 121 | Error | A pass failed, and the next one tries again |

## On the server

*Data collection > Hosts* shows `SAMPLE-WEB-01` in the group *Sample directory/Servers/Web* and `SAMPLE-SQL-01` in
*Sample directory/Servers*, each with the tags `ad.guid` and `ad.os` and the template *Windows by Zabbix agent*. The names are made
up, so their agent interfaces turn red after a while.

## Clean up

Stop the program, then delete the hosts and groups it made on the lab:

```bash
dotnet run --project samples/WindowsHostDiscovery -- --cleanup
```

> [!CAUTION]
> `--cleanup` deletes every host with the tag `ad.guid`, with its history. Against a production server, that is every host the
> service manages.

`.\Install-Service.ps1 -Uninstall` removes the service, its event source and its token. The hosts stay in Zabbix.

## Read next

[Keep hosts in step with Active Directory](../../docs/guides/active-directory-hosts.md) is the guide to this sample, and
[4. The API at scale](../../docs/sdk/04-api-at-scale.md) has the batches. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
