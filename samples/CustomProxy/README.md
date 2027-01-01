<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# CustomProxy

An active proxy of your own. It takes its configuration from the server as any proxy does, discovers websites from an inventory
of its own, checks each discovered item on that item's interval, and uploads the values. The inventory stands for any source a
proxy could collect from that Zabbix can't reach: a CMDB, a cloud API, a device's own protocol. It starts at
`ZabbixActiveProxy.CreateBuilder`, and `Setup.cs` creates and deletes what the proxy needs on the server.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server you may change, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL`, `ZABBIX_API_TOKEN` and
  `ZABBIX_SERVER` set as [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it)
  shows.
- The machine must reach the sites of `samples/CustomProxy/inventory.json`: `example`, at `https://example.com/`, and
  `frontend`, at `http://localhost:8080/`, the lab's frontend. Change `frontend` to your frontend's address for another server.

## Run it

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

```bash
dotnet run --project samples/CustomProxy -- --setup      # creates the proxy, its host, and the host's rule and prototypes
dotnet run --project samples/CustomProxy                 # runs the proxy until Ctrl+C
```

`--setup` creates only what the server doesn't have, so it can run again. The sample's names are the proxy `sample_sites`, the
host `sample-sites` and the host group `SDK samples/Sites`; `ZABBIX_PROXY_NAME` and `ZABBIX_PROXY_HOST` name another proxy and
host. Without the variables it needs, the program prints how to use it.

## Expected output

`--setup` prints what it created, with the ids the server gave:

```text
created: proxy sample_sites (65)
created: host group SDK samples/Sites (1427)
created: host sample-sites (12239), monitored by the proxy
created: discovery rule sites.discovery (56636), every 10m
created: item prototype site.http.status[{#SITE}], every 1m
created: item prototype site.http.time[{#SITE}], every 1m
created: trigger prototype "{#SITE} answers with an error"
The server takes a new proxy into its cache within its CacheUpdateFrequency, 10 seconds by default.
```

The proxy prints the configuration the server gave it, and each check it makes:

```text
Proxy sample_sites reports to localhost and checks 2 site(s): example, frontend. Press Ctrl+C to stop.
23:10:35 the server gave the proxy 1 item(s) to check
23:10:35 sites.discovery = [{"{#SITE}":"example"},{"{#SITE}":"frontend"}]
23:10:44 the server gave the proxy 5 item(s) to check
23:10:44 site.http.status[frontend] = 200
23:10:44 site.http.time[frontend] = 0.112
23:11:47 site.http.status[frontend] = 200
23:11:49 site.http.time[frontend] = 0.065
Stopped after 13 value(s) uploaded.
```

The one item at first is the discovery rule. The server discovers the two sites from the rule's value and gives the proxy their
four items a few seconds later. The lines for `example` are left out here: they have the same form, with the status 200, or with
`not supported:` and the reason on a machine that can't reach `example.com`. Until the server knows the proxy, right after
`--setup`, the program prints that the server refused the proxy, with the server's reason, and keeps asking.

## On the server

*Monitoring > Latest data* shows a status and a time for each site on the host `sample-sites`. *Administration > Proxies* shows
`sample_sites` with a *Last seen* of a few seconds, and the host's discovery rule lists its item prototypes and its trigger
prototype, which raises a problem when a site's status is 400 or more.

| Key | On the server | Answers |
| --- | --- | --- |
| `sites.discovery` | Discovery rule, External check, every 10 minutes | A row per site of `inventory.json`: `{#SITE}` |
| `site.http.status[<site>]` | Item prototype, External check, every minute | The site's HTTP status, redirects not followed |
| `site.http.time[<site>]` | Item prototype, External check, every minute | Seconds until the status came |

## Clean up

```bash
dotnet run --project samples/CustomProxy -- --cleanup
```

It deletes the host with its rule and history, the proxy, and the host group when no other host is in it:

```text
deleted: host sample-sites
deleted: proxy sample_sites
deleted: host group SDK samples/Sites
Nothing of the sample is left at http://localhost:8080/.
```

## How it works

- **One table answers the rule and the checks.** A `ZabbixItemDictionary` holds `sites.discovery`, answered from the inventory,
  and the provider `SiteChecks`, which answers `site.http.status` and `site.http.time`.
- **The proxy runs its own checks.** Every second, `CheckScheduler` reads `proxy.Configuration`, takes each External check item
  of an enabled host whose key the table answers, and checks it when `GetNextCheck` says it's due: phased by the item's id, as
  an agent schedules an active check, and an item new to the configuration at once. It writes the answer to `proxy.Store` as a
  `ZabbixValue`, or as not supported with the reason when the key isn't answered.
- **The store does the rest.** It numbers the values, sends them, keeps them while the server can't be reached (up to
  `OfflineBuffer`), and sends a page again when an upload fails; the server drops what it already has.
- **A key can't choose an address.** It names a site, and the address is the inventory's. Redirects aren't followed, so a moved
  site answers 301.

These are two kinds of discovery. The rows here are the rule's value, low-level discovery, uploaded as history. The proxy's
`DiscoveryStore` and `ZabbixProxyDiscovery` are network discovery, Zabbix's other feature, which finds hosts and services on a
network.

For a host per site instead of items on one host, give the rule a host prototype named `{#SITE}`, linked to a template whose
External check items have no parameter (`site.http.status`), and let the scheduler look the site up by the host's name.

## Read next

[11. Proxies](../../docs/sdk/11-proxies.md) explains what this sample uses. The [PowerShellProxy](../PowerShellProxy/README.md)
sample is the same proxy as a PowerShell session. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
