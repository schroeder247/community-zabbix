<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# CustomProxy

An active proxy of your own. It takes its configuration from the server as any proxy does, discovers websites from an
inventory of its own, checks each discovered item on that item's interval, and uploads the values. The inventory stands for
any source a proxy could collect from that Zabbix can't reach: a CMDB, a cloud API, a device's own protocol.

| Key | On the server | Answers |
| --- | --- | --- |
| `sites.discovery` | Discovery rule, External check, every 10 minutes | A row per site of `inventory.json`: `{#SITE}` |
| `site.http.status[<site>]` | Item prototype, External check, every minute | The site's HTTP status, redirects not followed |
| `site.http.time[<site>]` | Item prototype, External check, every minute | Seconds until the status came |

A trigger prototype raises a problem when a site's status is 400 or more.

## Run it

```bash
export ZABBIX_URL=https://zabbix.example/ ZABBIX_API_TOKEN=…
dotnet run --project samples/CustomProxy -- --setup    # the proxy sites-proxy, the host sites, its rule and prototypes
export ZABBIX_SERVER=zabbix.example
dotnet run --project samples/CustomProxy               # Ctrl+C stops it
```

The server takes a new proxy into its configuration cache at its next refresh (`CacheUpdateFrequency`), so the first values can
take that long. `ZABBIX_PROXY_NAME` names another proxy.

## How it works

- **One table answers the rule and the checks.** A `ZabbixItemDictionary` holds `sites.discovery`, answered from the inventory,
  and the provider `SiteChecks`, which answers `site.http.status` and `site.http.time`.
- **The proxy runs its own checks.** Every second, `CheckScheduler` reads `proxy.Configuration`, takes each External check item of
  an enabled host whose key the table answers, and checks it when `GetNextCheck` says it's due: phased by the item's id, as an
  agent schedules an active check, and an item new to the configuration at once. It writes the answer to `proxy.Store` as a
  `ZabbixValue`, or as not supported with the reason when the key isn't answered.
- **The store does the rest.** It numbers the values, sends them, keeps them while the server can't be reached (up to
  `OfflineBuffer`), and sends a page again when an upload fails; the server drops what it already has.
- **A key can't choose an address.** It names a site, and the address is the inventory's. Redirects aren't followed, so a
  moved site answers 301.

These are two kinds of discovery. The rows here are the rule's value, low-level discovery, uploaded as history. The proxy's
`DiscoveryStore` and `ZabbixProxyDiscovery` are network discovery, Zabbix's other feature, which finds hosts and services on a
network.

For a host per site instead of items on one host, give the rule a host prototype named `{#SITE}`, linked to a template whose
External check items have no parameter (`site.http.status`), and let the scheduler look the site up by the host's name.

The [PowerShellProxy](../PowerShellProxy/README.md) sample is the same proxy as a PowerShell session.

Provided "as is", without warranty of any kind: use at your own risk.
