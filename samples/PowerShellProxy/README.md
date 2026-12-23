<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PowerShellProxy

The [CustomProxy](../CustomProxy/README.md) sample as a PowerShell session. `CustomProxy.ps1 -Setup` creates the same proxy,
host, rule and prototypes with the module's commands, `CustomProxy.ps1 -Server` starts an active proxy session whose data
provider answers the rule from `inventory.json` and checks the sites, and `CustomProxy.ps1 -Cleanup` deletes what `-Setup`
created.

## Prerequisites

- PowerShell 7.6 or later, with the `Community.Zabbix` and `Community.Zabbix.Proxy` modules
  ([Install](../../docs/start/install.md)), and a clone of this repository. Run the commands from its root.
- A Zabbix server you may change, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL`, `ZABBIX_API_TOKEN` and
  `ZABBIX_SERVER` set as [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it)
  shows.
- The machine must reach the sites of `samples/PowerShellProxy/inventory.json`: `example`, at `https://example.com/`, and
  `frontend`, at `http://localhost:8080/`, the lab's frontend. Change `frontend` to your frontend's address for another server.
  The server doesn't need to reach the session.

## Run it

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

```powershell
Import-Module Community.Zabbix, Community.Zabbix.Proxy
Connect-ZbxServer -Uri $env:ZABBIX_URL -ApiToken (ConvertTo-SecureString $env:ZABBIX_API_TOKEN -AsPlainText -Force)
./samples/PowerShellProxy/CustomProxy.ps1 -Setup
./samples/PowerShellProxy/CustomProxy.ps1 -Server "${env:ZABBIX_SERVER}:10051"
Start-Sleep -Seconds 120
Get-ZbxItem -Host sample-sites | Format-Table Key, LastValue
Stop-ZbxActiveProxy -Name sample_sites
```

`-Setup` creates only what the server doesn't have, so it can run again, and writes the ids. The sample's names are the proxy
`sample_sites`, the host `sample-sites` and the host group `SDK samples/Sites`; `-ProxyName`, `-HostName` and `-GroupName`
choose others. `-Server` starts the session, named after the proxy, and needs no API connection, only the trapper. `-Inventory`
names another file of sites than the sample's `inventory.json`.

## Expected output

`-Setup` writes what it created, and then the ids:

```text
created: proxy sample_sites (67)
created: host group SDK samples/Sites (1429)
created: host sample-sites (12241), monitored by the proxy
created: discovery rule sites.discovery (56646), every 10m
created: item prototype site.http.status[{#SITE}], every 1m
created: item prototype site.http.time[{#SITE}], every 1m
created: trigger prototype "{#SITE} answers with an error"

ProxyId GroupId HostId RuleId
------- ------- ------ ------
67      1429    12241  56646
```

Right after `-Setup`, the `-Server` step writes a warning that the server refused the proxy its configuration, and a few more of
the same kind follow: the server takes a new proxy into its cache within its `CacheUpdateFrequency`, 10 seconds by default, and
the session keeps asking. Against a Zabbix 7.0 server one more follows while the session changes from the newest version the module
knows to the server's. Then the session discovers the sites and checks each one every minute, and the last command shows a status and a time
for each site:

```text
Key                        LastValue
---                        ---------
site.http.status[example]  0
site.http.status[frontend] 200
site.http.time[example]    0
site.http.time[frontend]   0.029
```

A status of 0 is a site the machine didn't reach, as `example.com` here; it is 200 where the machine reaches it.

## On the server

*Monitoring > Latest data* shows the same four values on the host `sample-sites`, and *Administration > Proxies* shows
`sample_sites` with a *Last seen* of a few seconds while the session runs.

## Clean up

```powershell
./samples/PowerShellProxy/CustomProxy.ps1 -Cleanup
```

It stops the session when one runs, and deletes the host with its rule and history, the proxy, and the host group when no other
host is in it:

```text
deleted: host sample-sites
deleted: proxy sample_sites
deleted: host group SDK samples/Sites
```

## Keep it running

The script returns once the session has started. The session stays in the runspace, as every session of the modules does, until
`Stop-ZbxActiveProxy` or the runspace closes. So a `pwsh -File` run of `CustomProxy.ps1 -Server` alone ends the session as soon
as the script ends. To run the proxy as a service or in a container, start it from a script that ends with
`Wait-ZbxSession`:

```powershell
# Run-SitesProxy.ps1, started as: pwsh -NoProfile -NonInteractive -File ./Run-SitesProxy.ps1
Import-Module Community.Zabbix, Community.Zabbix.Proxy
./samples/PowerShellProxy/CustomProxy.ps1 -Server "${env:ZABBIX_SERVER}:10051"
Wait-ZbxSession -Name sample_sites
```

`Wait-ZbxSession` returns when the session has stopped, writes the warnings and errors the session logs as they happen,
and stops the session cleanly when the script is interrupted: Ctrl+C, or the SIGTERM a service manager or a container runtime
sends. The `-Server` step needs no API connection, only the trapper.
[Keep a session running](../../docs/powershell/08-automation.md#keep-a-session-running) says more.

## How the session differs from the C# proxy

- **It checks at each upload.** The session runs the SDK's active proxy without a trapper. It pulls its configuration every
  `-RefreshInterval`, 5 seconds here, and asks its providers before each upload, every second. The script registers one,
  under the name `Sites` (`-ProviderName`), which checks what's due then and writes a `New-ZbxProxyHistoryItem` row for each
  value. Each item keeps its own schedule through `[Community.Zabbix.ZabbixIntervalExtensions]::GetNextCheck`,
  as the C# proxy's does.
- **It keeps nothing of the provider's.** A provider's rows are made when they're sent: an upload that fails asks the provider
  again, and the proxy's retries and its hold while the server disables uploads are the SDK's. The C# proxy's store keeps its
  values until the server takes them.
- **No ids.** The provider gives its rows no id. The session numbers each row above every id it has sent, as a proxy must.
- **The provider runs apart.** The session runs it on a runspace of its own, from the scriptblock's text alone, so the provider
  reads and checks the inventory itself, from the path the script hands it with `-ArgumentList`: the file stays data, and none
  of it becomes code. The script runs the provider once first, so a bad file fails at once. `$script:` variables keep the sites
  and the schedule from one run to the next. `GetNextCheck` is in the agent library, `Community.Zabbix.Agent.dll`, which
  `Community.Zabbix.Proxy` loads when it's imported, so that runspace finds it too.
- **Redirects come as exceptions.** `Invoke-WebRequest -MaximumRedirection 0` reports a redirect it doesn't follow, as it does
  an error status, with an `HttpResponseException` that carries the response.

## Read next

[7. Proxies and connectors](../../docs/powershell/07-proxies.md) explains what this sample uses. The [samples](../README.md)
list the others.

Provided "as is", without warranty of any kind: use at your own risk.
