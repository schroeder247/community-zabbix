<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# GettingStarted

The program docs/sdk/01-quickstart.md builds step by step. It creates and deletes objects, so run it against a lab server. args: <frontend address> <token file> <trapper address> [name prefix] Ctrl+C, or a server that takes no value for two minutes, ends the wait to send, and the objects are deleted all the same.

| Shows | Starts at | Needs |
| --- | --- | --- |
| The whole program from [Get started](../../docs/sdk/01-quickstart.md): create a host, send a value, read it back, and clean up | `new ZabbixClient`, `new ZabbixWireClient` | A lab server, and its address and token as arguments |

## Run it

From the repository root:

```bash
dotnet run --project samples/GettingStarted -- https://zabbix.example/ zabbix.token zabbix.example:10051
```

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[Get started with the SDK](../../docs/sdk/01-quickstart.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
