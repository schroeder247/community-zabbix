<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# MinimalApi

An ASP.NET Core application: a keyed API client from configuration, an endpoint that reads hosts through it, a Zabbix connector's events handled by a service, and the client's health check.

| Shows | Starts at | Needs |
| --- | --- | --- |
| An ASP.NET Core application: a keyed client from configuration injected into an endpoint, a connector's events handled by a service, and the client's health check at `/healthz` | `builder.AddZabbixClient`, `builder.AddZabbixConnector`, `MapZabbixConnector` | `Zabbix__Clients__prod__ApiToken`, or `ConnectionStrings__prod` as `Endpoint=…;ApiToken=…` |

## Run it

From the repository root:

```bash
export Zabbix__Clients__prod__ApiToken=…
export ConnectionStrings__prod=…
dotnet run --project samples/MinimalApi
```

## Read next

[Configuration](../../docs/sdk/13-configuration.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
