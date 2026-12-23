<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PassiveAgent

Listens on port 10050 and answers polls with a key of its own, `app.version`, as Zabbix's agent answers a server or
`zabbix_get`. Only the addresses you name may poll it: this machine, and each address or network you give as an argument. It
starts at `ZabbixPassiveAgent.CreateBuilder` with `AllowPeer` and `AddItem`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root. The agent
  listens with Kestrel, so it uses the ASP.NET Core runtime, which the SDK brings.
- Port 10050 free on this machine. Nothing is needed on a server to read the agent from this machine.
- For the lab's server to poll it too: a host with an agent interface at this machine's address, and an item of type *Zabbix
  agent* with the key `app.version`. The [LabSetup](../LabSetup/README.md) sample creates them as `sample-passive-01` when you
  give it this machine's address as the server reaches it: `dotnet run --project samples/LabSetup -- --address 172.18.0.1`.

## Run it

```bash
dotnet run --project samples/PassiveAgent                     # this machine may poll
dotnet run --project samples/PassiveAgent -- 172.18.0.0/16    # and the lab's Docker network, where its server polls from
```

Then read the key from a second terminal, as a server would, with the [ReadAgentItem](../ReadAgentItem/README.md) sample:

```bash
dotnet run --project samples/ReadAgentItem -- 127.0.0.1 app.version
```

Ctrl+C stops the agent. An argument that isn't an address or a network ends the program with a line that says so.

## Expected output

```text
Answering app.version to 127.0.0.1, 172.18.0.0/16. Press Ctrl+C to stop.
info: Community.Zabbix.ZabbixListener[6000] Listening on 0.0.0.0:10050, accepting Unencrypted, peers 127.0.0.1,172.18.0.0/16
info: Community.Zabbix.ZabbixListener[6001] Listener stopped
Stopped.
```

The `info:` lines are the listener's own log, which the sample sends to the console with `UseLogging`. The second terminal
prints the answer:

```text
app.version at 127.0.0.1: 2.4.1
```

## On the server

With the host `sample-passive-01` and the Docker network among the peers, *Monitoring > Latest data* shows `2.4.1` for its
`app.version` within 30 seconds, and the host's agent availability turns green. Without the network among the peers, the agent
turns the server away and the availability turns red.

## Clean up

`dotnet run --project samples/LabSetup -- --cleanup` deletes the host `sample-passive-01`. The agent itself leaves nothing
behind.

## Read next

[Answer the server's polls](../../docs/sdk/07-agents.md#answer-the-servers-polls) explains what this sample uses. The
[samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
