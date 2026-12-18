<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# QueryApi

Lists every host through the JSON-RPC API, then the latest values of the first one. Behind an HTTP proxy, set ZABBIX_HTTP_PROXY: the client is then built with WithProxy, which keeps the SDK's own handler settings (its connection lifetime, which follows DNS).

| Shows | Starts at | Needs |
| --- | --- | --- |
| List hosts and read their latest values through the API | `new ZabbixClient`; `ZabbixClient.CreateBuilder` with `WithProxy` | `ZABBIX_URL`, `ZABBIX_API_TOKEN` |

## Run it

From the repository root:

```bash
export ZABBIX_URL=https://zabbix.example/
export ZABBIX_API_TOKEN=<your API token>
dotnet run --project samples/QueryApi
```

## Read next

[The API client](../../docs/sdk/02-api-client.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
