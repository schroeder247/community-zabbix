<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Choose a package

Start from what you want to do. Each package brings the ones it depends on, so you add only the ones you use.

```mermaid
flowchart LR
    manage["Manage Zabbix"] --> sdk["Community.Zabbix.Sdk"]
    values["Send values, or read an agent"] --> wire["Community.Zabbix.Wire"]
    agent["Run an agent that connects to the server"] --> agentp["Community.Zabbix.Agent"]
    listen["Run a proxy, a listener, or a passive agent"] --> proxy["Community.Zabbix.Proxy"]
```

In PowerShell, there are three modules:

| To | Module |
| --- | --- |
| Manage Zabbix, send values, or read an agent | `Community.Zabbix` |
| Run an active or a passive agent in your session | `Community.Zabbix.Agent` |
| Run a proxy in your session, or read a connector's stream | `Community.Zabbix.Proxy` |

## Two clients, two protocols

| | `ZabbixClient` | `ZabbixWireClient` |
| --- | --- | --- |
| Talks to | The frontend's API, over HTTPS | A server, proxy or agent, over TCP |
| Use it to | Read and change configuration, read history and problems | Send values, read an item from an agent, ask for the server's status |
| Needs | An API token, or a user name and password | Usually no login. The server's status and queue need a token. |
| Package | `Community.Zabbix.Sdk` | `Community.Zabbix.Wire` |

## Which agent

| You want | Use |
| --- | --- |
| Your code to decide what to send, and when | `ZabbixPushAgent`, in `Community.Zabbix.Agent` |
| The server to decide, and the agent can reach the server | `ZabbixActiveAgent`, in `Community.Zabbix.Agent` |
| The server to decide, and the server can reach the agent | `ZabbixPassiveAgent`, in `Community.Zabbix.Proxy` |

> [!NOTE]
> `Community.Zabbix.Proxy` needs the ASP.NET Core runtime as well as the .NET runtime, and so does every application that references
> it. The PowerShell modules don't: they carry the parts they use. See
> [The runtimes an application needs](../start/install.md#the-runtimes-an-application-needs).

## Add-ons

| To | Package |
| --- | --- |
| Keep unsent values in a database across restarts | `Community.Zabbix.Agent.Storage.EntityFrameworkCore` |
| Load item keys from a plugin folder | `Community.Zabbix.Agent.Plugins` |
| Monitor the other .NET applications on a host | `Community.Zabbix.Agent.DotNet` |
| Test code that calls the API, with a fake API | `Community.Zabbix.Testing` |
| Test an agent, with a fake server | `Community.Zabbix.Testing.Server` |

**Next:** [Install](../start/install.md), or read [what each part is for](../start/overview.md).
