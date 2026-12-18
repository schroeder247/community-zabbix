<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Choose a package

Start from what you want to do. Each package brings the ones it depends on, so you add only the ones you use.

```mermaid
flowchart TD
    start{"What do you want to do?"}
    start -- "Manage Zabbix: hosts, items, problems" --> lang1{"From"}
    start -- "Send values, or read an agent" --> lang2{"From"}
    start -- "Run an agent" --> who{"Who connects?"}
    start -- "Run a proxy or a listener" --> lang3{"From"}
    lang1 -- "C#" --> sdk["Community.Zabbix.Sdk"]
    lang1 -- "PowerShell" --> mod["Community.Zabbix module"]
    lang2 -- "C#" --> wire["Community.Zabbix.Wire"]
    lang2 -- "PowerShell" --> mod
    who -- "The agent, from C#" --> agent["Community.Zabbix.Agent"]
    who -- "The server, from C#" --> proxy["Community.Zabbix.Proxy"]
    who -- "Either, from PowerShell" --> amod["Community.Zabbix.Agent module"]
    lang3 -- "C#" --> proxy
    lang3 -- "PowerShell" --> pmod["Community.Zabbix.Proxy module"]
```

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

## Add-ons

| To | Package |
| --- | --- |
| Keep unsent values in a database across restarts | `Community.Zabbix.Agent.Storage.EntityFrameworkCore` |
| Load item keys from a plugin folder | `Community.Zabbix.Agent.Plugins` |
| Monitor the other .NET applications on a host | `Community.Zabbix.Agent.DotNet` |
| Test code that calls the API, with a fake API | `Community.Zabbix.Testing` |
| Test an agent, with a fake server | `Community.Zabbix.Testing.Server` |

**Next:** [Install](../start/install.md), or read [what each part is for](../start/overview.md).
