<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ReadAgentItem

Reads one item from an agent, as `zabbix_get` does, and prints the answer or the agent's reason for refusing the key. It starts
at `new ZabbixWireClient` and `GetAgentItemAsync`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- An agent that lets this machine read it: its `Server` setting must list your address. The [lab](../../docs/start/lab.md)'s
  agent listens at `localhost:10060` and admits every address. The [PassiveAgent](../PassiveAgent/README.md) sample is another.

## Run it

```bash
dotnet run --project samples/ReadAgentItem                              # system.uname from the lab's agent, localhost:10060
dotnet run --project samples/ReadAgentItem -- 127.0.0.1 app.version     # an agent and a key of your own; the port is 10050 unless you name one
```

## Expected output

```text
system.uname at localhost:10060: Linux 849751e24504 6.18.44-fc-v3140 #1 SMP PREEMPT_DYNAMIC @0 x86_64
```

A key the agent doesn't answer is its reason, with the exit code 1, and so is an agent that can't be reached:

```text
nokey at localhost:10060 is not supported: Unknown metric nokey
```

```text
system.uname at localhost:9: Connection refused
Usage: dotnet run --project samples/ReadAgentItem [-- <agent>[:<port>] [<key>]]
```

## On the server

Nothing: the sample talks to the agent, and no server takes part.

## Clean up

Nothing to clean up: the sample only reads.

## Read next

[5. The wire client](../../docs/sdk/05-wire-client.md) explains what this sample uses. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
