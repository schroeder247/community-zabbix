<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PerfCounters

A passive agent that answers Windows performance counters. `win.perf.discovery[Processor]` lists the category's instances as
`{#INSTANCE}` rows, and `win.perf.get[Processor]` answers every counter of every instance as one JSON document, which dependent
item prototypes read with JSONPath. It starts at `ZabbixPassiveAgent.CreateBuilder`.

## Prerequisites

- Windows, and a clone of this repository with the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11
  where that is the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root, in
  PowerShell.
- For the server to poll it: a Zabbix server or proxy that reaches this machine on port 10050.

## Run it

```powershell
$env:ZABBIX_SERVER = '10.0.0.10'                       # the server or proxy: the one peer the agent answers
dotnet run --project samples/PerfCounters
```

Here `ZABBIX_SERVER` isn't a destination: a passive agent sends nothing, and the variable names the one address or DNS name that
may poll it. Without it, only this machine may. The agent answers on port 10050 until Ctrl+C.

To see an answer without a Zabbix server, leave `ZABBIX_SERVER` unset and read a key from a second terminal with the
[ReadAgentItem](../ReadAgentItem/README.md) sample:

```powershell
dotnet run --project samples/ReadAgentItem -- 127.0.0.1 'win.perf.discovery[Processor]'
```

## Expected output

The agent prints what it answers and to whom:

```text
Answering win.perf.discovery[<category>] and win.perf.get[<category>] on port 10050 to 10.0.0.10. Press Ctrl+C to stop.
```

On another system than Windows the sample builds, says so, and ends with exit code 1:

```text
PerfCounters reads Windows performance counters: run it on Windows.
```

## On the server

1. Give the host a Zabbix agent interface at the Windows machine's address, port 10050.
2. Create a discovery rule of type *Zabbix agent* with the key `win.perf.discovery[Processor]`.
3. Create an item of type *Zabbix agent* with the key `win.perf.get[Processor]`, the type of information *Text*, and a timeout
   of 5 s: a category's first read takes its second sample a second after the first.
4. Under the rule, create item prototypes of type *Dependent item* on that item, each with a JSONPath preprocessing step such as
   `$['{#INSTANCE}']['% Processor Time']`.

## Clean up

The sample creates nothing on the server. Delete the rule and the item you created for it.

## Read next

[8. Custom items](../../docs/sdk/08-custom-items.md) explains what this sample uses. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
