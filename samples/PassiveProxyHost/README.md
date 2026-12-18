<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PassiveProxyHost

A passive proxy in a worker service, registered by its door on the host builder and set up from appsettings.json. The server connects to it: it pushes the configuration and pulls the values the site's agents and senders gave the proxy's trapper. A database keeps the values the server hasn't taken yet across a restart, and a service from the container answers the tasks the server hands the proxy.

| Shows | Starts at | Needs |
| --- | --- | --- |
| A worker service with a passive proxy, which the server connects to: the values its site sends it are kept in a SQLite database until the server takes them, and a service from the container answers the server's tasks | `builder.AddZabbixPassiveProxy`, `UseEntityFrameworkStore`, `OnTask` | The proxy in the server's configuration as a passive proxy at this machine's address, and the server's version and address in `appsettings.json` |

## Run it

From the repository root:

```bash
dotnet run --project samples/PassiveProxyHost
```

## Read next

[Proxies](../../docs/sdk/11-proxies.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
