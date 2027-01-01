<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Single-file programs

Each program is one C# file, which `dotnet run` builds and runs with no project file. They're the quickest way to try the SDK:
in [a codespace](../../docs/start/lab.md#use-a-codespace), every one runs against the lab server.

| Program | What it does | Needs |
| --- | --- | --- |
| `ListHosts.cs` | Prints the server's API version and every host with its status | `ZABBIX_URL`, `ZABBIX_API_TOKEN` |
| `SendValue.cs` | Sends one value to a trapper item, as `zabbix_sender` does | `ZABBIX_SERVER`; the host, the key and the value as arguments |
| `WatchGroup.cs` | Prints each new value of a host group's hosts, until Ctrl+C | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; the group as an argument |
| `ActiveAgent.cs` | Answers `app.version` in the server's active checks, until Enter | `ZABBIX_SERVER`; the host as an argument, `sample-web-01` without one |
| `LoadPlugin.cs` | Loads a plugin from a folder into an agent, and asks the agent for a key | A published plugin, such as [ItemPlugin](../ItemPlugin/README.md); no server |

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it and runs a file as a program. Run the commands from the
  repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL`, `ZABBIX_API_TOKEN` and `ZABBIX_SERVER`
  set as [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows. A codespace
  sets them.
- On the server, a host `sample-web-01` with a trapper item `app.requests` and an item `app.version` of type *Zabbix agent
  (active)*, for `SendValue.cs` and `ActiveAgent.cs`. The [LabSetup](../LabSetup/README.md) sample creates them:
  `dotnet run --project samples/LabSetup`.

## Run it

Arguments go after `--`:

```bash
dotnet run samples/SingleFile/ListHosts.cs
dotnet run samples/SingleFile/SendValue.cs -- sample-web-01 app.requests 7
dotnet run samples/SingleFile/WatchGroup.cs -- 'SDK samples'
dotnet run samples/SingleFile/ActiveAgent.cs
```

`WatchGroup.cs` runs until Ctrl+C and `ActiveAgent.cs` until Enter. A program whose variable or argument is missing prints what
to set and ends with exit code 2. `LoadPlugin.cs` needs a plugin first, which the [ItemPlugin](../ItemPlugin/README.md) sample
publishes:

```bash
dotnet publish samples/ItemPlugin -o ~/zabbix-plugins/ItemPlugin
dotnet run samples/SingleFile/LoadPlugin.cs -- ~/zabbix-plugins ItemPlugin app.uptime
```

## Expected output

`ListHosts.cs`, on a lab server with LabSetup's hosts:

```text
Zabbix API 7.0.32
sample-web-01: Enabled
sample-orders-01: Enabled
sample-push-01: Enabled
sample-worker-01: Enabled
sample-branch-01: Enabled
Zabbix server: Enabled
```

`SendValue.cs`:

```text
processed 1, failed 0
```

`WatchGroup.cs`, while the two programs around it run. Its first read prints the latest value of each item, and each later read
the values that are new:

```text
Watching the host group 'SDK samples' at http://localhost:8080/, a read every 10 seconds. Press Ctrl+C to stop.
23:41:37  sample-web-01  app.requests = 7
23:42:04  sample-web-01  app.requests = 8
stopped: 7 reads, 0 failed
```

`ActiveAgent.cs`, stopped with Enter after 45 seconds:

```text
Answering app.version for sample-web-01 at localhost.
Press Enter to stop.
Stopped after 6 answer(s).
```

For a host the server doesn't have, it prints the server's reason in place of the first line:

```text
The server at localhost refused the host nohost: host [nohost] not found
```

`LoadPlugin.cs`, with the plugin's folder under the home directory of the user `root`:

```text
Loaded ItemPlugin from /root/zabbix-plugins
app.uptime: 0
```

## On the server

*Monitoring > Latest data* shows the value `SendValue.cs` sent, for `app.requests` of `sample-web-01`, and `2.4.1` for
`app.version` while `ActiveAgent.cs` runs. The item that asks for the key is configuration on the server: on a host of your own,
create an item of type *Zabbix agent (active)* with the key `app.version` and the type of information *Character*, in the
frontend, through [the API](../../docs/sdk/02-api-client.md#create-and-update-objects), or with the PowerShell module.

## Clean up

The values stay in the items' history. `dotnet run --project samples/LabSetup -- --cleanup` deletes the host with its history.
Delete the folder `~/zabbix-plugins`.

## A program of your own

Each program names the library it uses with `#:project`, so it runs from a clone of this repository. A program of your own names
the package instead, `#:package Community.Zabbix.Sdk@1.0.0-rc.1`, from a feed that has it, as
[Install](../../docs/start/install.md) shows.

The programs build with the samples' rules, warnings as errors included, and CI builds each one. Each restores from a lock file
of its own, `<Program>.lock.json`.

## Read next

[1. Your first program](../../docs/sdk/01-quickstart.md) starts the SDK's learning path. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
