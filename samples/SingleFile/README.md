<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Single-file programs

Each program is one C# file, which `dotnet run` builds and runs with no project file. They're the quickest way to try the SDK:
in [a codespace](../../docs/learn/lab.md#use-a-codespace), every one runs as it is against the lab server.

| Program | What it does | Needs |
| --- | --- | --- |
| `ListHosts.cs` | Prints the server's API version and every host with its status | `ZABBIX_URL`, `ZABBIX_API_TOKEN` |
| `SendValue.cs` | Sends one value to a trapper item, as `zabbix_sender` does | `ZABBIX_SERVER`; the host, the key and the value as arguments |
| `WatchGroup.cs` | Prints each new value of a host group's hosts, until Ctrl+C | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; the group as an argument |
| `ActiveAgent.cs` | Answers `app.version` in the server's active checks, until Enter | `ZABBIX_SERVER`; the host as an argument |

Run one from the repository root. Arguments go after `--`:

```bash
dotnet run samples/SingleFile/ListHosts.cs
dotnet run samples/SingleFile/SendValue.cs -- lab-web-01 app.requests 42
dotnet run samples/SingleFile/WatchGroup.cs -- 'Zabbix servers'
dotnet run samples/SingleFile/ActiveAgent.cs -- lab-db-01
```

- In a codespace, the lab sets `ZABBIX_URL`, `ZABBIX_SERVER`, and `ZABBIX_API_TOKEN`. Elsewhere, set them as
  [Run a lab server](../../docs/learn/lab.md#point-the-samples-and-scripts-at-it) shows.
- `SendValue.cs` needs the host and a trapper item with the key. The PowerShell path's
  [exercise 3.1](../../docs/learn/powershell.md#level-3-send-read-and-watch-values) creates one, and so does the
  [GettingStarted sample](../GettingStarted/Program.cs).
- `ActiveAgent.cs` only answers. The item that asks for the key is configuration on the server: on the host, an item of type
  *Zabbix agent (active)* with the key `app.version` and the type of information *Character*. Create it in the frontend, through
  [the API](../../docs/guides/api-client.md#create-and-update-objects), or with the PowerShell module.
- Each program names the library it uses with `#:project`, so it runs from a clone of this repository. A program of your own
  names the package instead, `#:package Community.Zabbix.Sdk@1.0.0-alpha.1`, from a feed that has it, as
  [Install](../../docs/INSTALL.md) shows.

The programs build with the samples' rules, warnings as errors included, and CI builds each one. Each restores from a lock file of
its own, `<Program>.lock.json`.

Provided "as is", without warranty of any kind: use at your own risk.
