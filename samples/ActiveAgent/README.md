<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ActiveAgent

Asks the server which active checks a host has, and answers them: a key of its own for each item, beside Zabbix's own keys. With
`ZABBIX_AGENT_CONF` naming a `zabbix_agentd.conf` or `zabbix_agent2.conf`, the agent takes its server, host name, timeouts, key
rules and TLS settings from that file, as Zabbix's agent on the same host does. It starts at `ZabbixActiveAgent.CreateBuilder`
with `AddItem`, and at `AddZabbixAgentFile` for the file.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_SERVER` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.
- On the server, a host `sample-web-01` with two items of type *Zabbix agent (active)*, `app.version` (character) and
  `app.disk.free[/]`. The [LabSetup](../LabSetup/README.md) sample creates them: `dotnet run --project samples/LabSetup`.

## Run it

```bash
dotnet run --project samples/ActiveAgent                 # for the host sample-web-01
dotnet run --project samples/ActiveAgent -- my-host      # for a host of your own
```

Or name the configuration file of Zabbix's agent on the same machine, in place of `ZABBIX_SERVER`. The agent then takes its
server from the file's `ServerActive`, and answers for the host the file's `Hostname` names:

```bash
export ZABBIX_AGENT_CONF=/etc/zabbix/zabbix_agentd.conf
dotnet run --project samples/ActiveAgent
```

Ctrl+C stops the agent. With neither variable the program prints how to use it. On Windows, give the host an item
`app.disk.free[C:\]` instead: the key's parameter is the drive.

## Expected output

```text
Answering app.version and app.disk.free[<path>] for sample-web-01 in the active checks of localhost. Press Ctrl+C to stop.
info: Community.Zabbix.Hosting.ZabbixActiveAgentDestination[3200] Active agent sample-web-01 received 2 item(s), revision 819
23:24:20 sent 2 answer(s), 2 in all
23:24:30 sent 1 answer(s), 3 in all
23:24:35 sent 1 answer(s), 4 in all
23:25:00 sent 1 answer(s), 5 in all
23:25:05 sent 1 answer(s), 6 in all
Stopped after 6 answer(s).
```

The lines that start with `info:` or `warn:` are the agent's own log, which the sample sends to the console with `UseLogging`;
the lines that start with a time are the sample's, read from the agent's `Status`. A host the server doesn't know is event 3201.
The log leaves the server's reason out, since Zabbix echoes the request into it, so the sample prints it from
`Status.LastRefusal`:

```text
warn: Community.Zabbix.Hosting.ZabbixActiveAgentDestination[3201] Active agent nohost: the server refused the active checks request: (null)
23:48:37 the server refused the host: host [nohost] not found
```

## On the server

*Monitoring > Latest data* shows, for `sample-web-01`, `2.4.1` for `app.version` and the free bytes of `/` for
`app.disk.free[/]`, each with a new value every 30 seconds.

## Clean up

The values stay in the items' history. `dotnet run --project samples/LabSetup -- --cleanup` deletes the host with its history.

## Read next

[7. Agents](../../docs/sdk/07-agents.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
