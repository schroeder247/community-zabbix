<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# WindowsServices

A passive agent for Windows that answers its services as discovery rows and states, and restarts a service when Zabbix runs the
command `restart-service <name>` on the host, for the services you list and no others. It starts at
`ZabbixPassiveAgent.CreateBuilder`, and `RestartPolicy.cs` holds the rules that keep the restart safe.

## Prerequisites

- Windows, and a clone of this repository with the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11
  where that is the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root, in
  PowerShell.
- For the server to poll it: a Zabbix server or proxy that reaches this machine on port 10050.
- For restarts: the host's pre-shared key in a file, in hex, and its identity, as the host's *Encryption* tab holds them.

## Run it

Without restarts, the agent only reads:

```powershell
$env:ZABBIX_SERVER = '10.0.0.10'                       # the server or proxy: the one peer the agent answers
dotnet run --project samples/WindowsServices
```

With restarts, name the services and the key:

```powershell
$env:ZABBIX_SERVER = '10.0.0.10'
$env:ZABBIX_RESTARTABLE_SERVICES = 'Spooler,W3SVC'     # unset: no restarts at all
$env:ZABBIX_PSK_IDENTITY = 'web-01'                    # the host's pre-shared key, as its Encryption tab holds it
$env:ZABBIX_PSK_FILE = 'C:\ProgramData\zabbix\web-01.psk'
dotnet run --project samples/WindowsServices
```

Here `ZABBIX_SERVER` isn't a destination: a passive agent sends nothing, and the variable names the one address or DNS name that
may poll it. Without it, only this machine may. The agent answers on port 10050 until Ctrl+C. With services named and no key,
the program says which variables to set and ends with exit code 2.

## Expected output

The agent prints what it answers and to whom, and whether it restarts services:

```text
Answering win.service.discovery and win.service.state[<name>] on port 10050 to 10.0.0.10. Press Ctrl+C to stop.
Restarts are off: ZABBIX_RESTARTABLE_SERVICES names no service.
```

With the second set of variables the second line is `Restarts are on, over the pre-shared key only, for: Spooler, W3SVC.`, and
each command the agent takes or refuses follows as a line with the time, the key and the outcome.

On another system than Windows the sample builds, says so, and ends with exit code 1:

```text
WindowsServices reads and restarts Windows services: run it on Windows.
```

## On the server

1. Give the host a Zabbix agent interface at the Windows machine's address, port 10050, and for restarts, on its *Encryption*
   tab, connections to the host with PSK.
2. Create a discovery rule of type *Zabbix agent* with the key `win.service.discovery`, and an item prototype
   `win.service.state[{#SERVICE.NAME}]`.
3. For restarts, create the script *Restart Spooler*: type *Script*, executed on *Zabbix agent*, the command
   `restart-service Spooler`. With the scope *Manual host action* it runs from the host's menu and shows the outcome; with
   *Action operation* an action runs it and reads no result.

| Key | Answers |
| --- | --- |
| `win.service.discovery` | A row per service: `{#SERVICE.NAME}`, `{#SERVICE.DISPLAYNAME}`, `{#SERVICE.STARTTYPE}`, and `{#SERVICE.RESTARTABLE}` (1 when this agent may restart it) |
| `win.service.state[<name>]` | 1 stopped, 2 starting, 3 stopping, 4 running, 5 continuing, 6 pausing, 7 paused |
| `system.run[restart-service <name>,<mode>]` | The restart, for a listed service only |

These are the sample's own keys. Zabbix's `service.*` keys are planned for the `Community.Zabbix.Agent.Windows` package
([ADR 0015](../../docs/adr/0015-dotnet-measures-as-items.md)).

## Clean up

The sample creates nothing on the server. Delete the rule and the script you created for it, and the entry you added to a
service's security descriptor (below).

## What keeps the restart safe

- **Off unless you list services.** Without `ZABBIX_RESTARTABLE_SERVICES`, the agent has no `system.run` handler and no rule
  that allows one, and Zabbix's default rule, `DenyKey=system.run[*]`, refuses every command.
- **Two gates.** The agent's key rules hold exactly `AllowKey=system.run[restart-service <name>,*]` for each listed service, as
  Zabbix advises for remote commands: exact commands, never `system.run[*]`. Then the handler takes only
  `restart-service <name>`, with a listed name and a mode of `wait` or `nowait`. Anything else is refused: "This agent restarts
  only Spooler, W3SVC." A name with a wildcard, a comma, a bracket, a quote or a space isn't taken onto the list.
- **No shell and no process.** The restart is two calls to the service control manager, `Stop` and `Start`. Nothing is killed.
- **Never under running dependents.** A service that running services depend on isn't stopped, and the answer names them.
- **Its own time.** A restart has 60 seconds for the stop and the start together, apart from the check's deadline. When a
  script's timeout runs out first, the agent answers that the key didn't answer in time and the restart goes on, so a check's
  deadline never leaves a service stopped. A service that doesn't stop within the 60 seconds isn't started, and the outcome
  names the state it's in.
- **Once at a time, and not again soon.** A service restarts once at a time, and not again within 5 minutes of the last restart
  the agent took, so an action that repeats can't keep restarting it.
- **Only the server, over its key.** The agent answers only `ZABBIX_SERVER`, and with restarts on it refuses unencrypted
  connections.
- **Audited.** Each command, taken or refused, and each outcome is written to standard output with its key and the time. The
  audit doesn't name the peer, which an item handler isn't given; the only peer is `ZABBIX_SERVER`.

## Run it as an account that can do only this

Run the agent as a dedicated account, such as a local user or a group managed service account, that isn't an administrator and
isn't LocalSystem. Then grant that account, on each listed service and nothing else, the four rights a restart uses:

| Right | SDDL | For |
| --- | --- | --- |
| `SERVICE_QUERY_STATUS` | `LC` | The state |
| `SERVICE_ENUMERATE_DEPENDENTS` | `SW` | The dependents check |
| `SERVICE_STOP` | `WP` | The stop |
| `SERVICE_START` | `RP` | The start |

A service's rights are its security descriptor. Read it, add one entry for the account to its `D:` part, and write it back:

```powershell
sc.exe sdshow Spooler        # the descriptor now: copy all of it
# Add (A;;LCSWWPRP;;;<SID>) inside D:, where <SID> is the account's (Get-LocalUser zbx-agent | Select-Object SID).
sc.exe sdset Spooler "<the descriptor with the entry added>"
```

`sdset` replaces the whole descriptor, so start from the one `sdshow` printed and change nothing else. Reading every service's
row needs no grant: the service control manager lets signed-in accounts list services. A service whose configuration the account
can't read gets an empty `{#SERVICE.STARTTYPE}`.

## Read next

[8. Custom items](../../docs/sdk/08-custom-items.md) explains what this sample uses. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
