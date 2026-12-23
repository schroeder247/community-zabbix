<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# WmiQueries

A passive agent that answers WMI through the named queries of `queries.json`: `win.wmi.get[<query>]` as a JSON array for
dependent items, and `win.wmi.discovery[<query>]` as discovery rows, a macro per property. The file's queries are the system
(`os`), IIS's worker processes with their application pools in the command line (`iisPools`), which Zabbix's `proc.*` keys can't
match on Windows, and a DNS server's zones and A records (`dnsZones`, `dnsRecords`). It starts at
`ZabbixPassiveAgent.CreateBuilder`.

## Prerequisites

- Windows, and a clone of this repository with the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11
  where that is the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root, in
  PowerShell.
- For the server to poll it: a Zabbix server or proxy that reaches this machine on port 10050.
- To ask another machine than this one: `"machine"` set in `samples/WmiQueries/queries.json`, with `ZABBIX_WMI_USER` and
  `ZABBIX_WMI_PASSWORD` in the environment unless the agent's own account may ask it.

## Run it

```powershell
$env:ZABBIX_SERVER = '10.0.0.10'                       # the server or proxy: the one peer the agent answers
dotnet run --project samples/WmiQueries
```

Here `ZABBIX_SERVER` isn't a destination: a passive agent sends nothing, and the variable names the one address or DNS name that
may poll it. Without it, only this machine may. The agent answers on port 10050 until Ctrl+C.

To see an answer without a Zabbix server, leave `ZABBIX_SERVER` unset and read a key from a second terminal with the
[ReadAgentItem](../ReadAgentItem/README.md) sample:

```powershell
dotnet run --project samples/ReadAgentItem -- 127.0.0.1 'win.wmi.get[os]'
```

## Expected output

The agent prints what it answers and to whom:

```text
Answering win.wmi.get[<query>] and win.wmi.discovery[<query>] on port 10050 to 10.0.0.10. Press Ctrl+C to stop.
```

On another system than Windows the sample builds, says so, and ends with exit code 1:

```text
WmiQueries reads Windows Management Instrumentation: run it on Windows.
```

## On the server

1. Give the host a Zabbix agent interface at the Windows machine's address, port 10050.
2. Create an item of type *Zabbix agent* with the key `win.wmi.get[os]`, the type of information *Text*: its value is the `os`
   query's rows as a JSON array, which dependent items read with JSONPath.
3. For a query that returns many rows, such as `iisPools`, create a discovery rule of type *Zabbix agent* with the key
   `win.wmi.discovery[iisPools]`, and item prototypes that depend on an item `win.wmi.get[iisPools]`.

## Clean up

The sample creates nothing on the server. Delete the items and the rule you created for it.

## Read next

[8. Custom items](../../docs/sdk/08-custom-items.md) explains what this sample uses. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
