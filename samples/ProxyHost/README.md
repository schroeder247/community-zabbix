<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ProxyHost

A site's worker, each part registered by its door on the host builder and set up from appsettings.json: an active proxy for the site's agents, and an intake listener whose values a wire client sends on to the server.

| Shows | Starts at | Needs |
| --- | --- | --- |
| A worker service with an active proxy for a site's agents, and an intake listener whose values a wire client sends on through the send loop, each registered by its door on the host builder and set up from `appsettings.json` | `builder.AddZabbixActiveProxy`, `builder.AddZabbixListener`, `builder.AddZabbixWireClient`, `DrainAsync` | `ConnectionStrings__site-01` and `ConnectionStrings__upstream`, or the servers in `appsettings.json` |

## Run it

From the repository root:

```bash
export ConnectionStrings__site-01=…
export ConnectionStrings__upstream=…
dotnet run --project samples/ProxyHost
```

## Read next

[Proxies](../../docs/sdk/11-proxies.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
