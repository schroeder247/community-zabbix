<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Overview

Community Zabbix is a .NET SDK and three PowerShell modules for Zabbix 7.0, 7.4 and 8.0. This page explains why the
project exists, what each part is for, how they fit together, and where to learn it.

## Why it exists

Zabbix is reached in two ways. Its JSON-RPC API manages configuration: hosts, templates, users and everything else you
set up in the frontend. Its own TCP protocol carries monitoring data: values from agents and senders, checks, and the
server's status. Zabbix ships command-line tools for the protocol (`zabbix_sender`, `zabbix_get`) and C programs for the
agent and proxy, but nothing for .NET or PowerShell. Teams end up writing JSON by hand, shelling out to command-line
tools, or running extra agents beside their applications.

This project covers both sides natively:

- **Typed API access.** The generated model covers 244 named methods across the three versions. Types rule out
  many invalid queries at compile time. Others fail locally when built, such as asking `Include` for a scalar field.
  The SDK checks known methods, get options and explicitly refused fields against the connected version.
  Some operations use other calls on older versions. The server validates the remaining inputs, including
  fields outside the local checks. Unknown method names can still be sent.
- **The Zabbix protocol as .NET classes.** Send values, read agents, and run agents, proxies and listeners inside your own
  applications, so your code answers the server directly.
- **PowerShell built on the SDK.** Commands share the SDK's types and rules for safe retries. They report
  PowerShell error records and make one attempt by default. Use `-MaximumRetryCount` to opt into retries.
  The SDK's default resilience pipeline retries eligible calls automatically.
- **Standard .NET throughout.** Dependency injection, `IConfiguration`, `ILogger`, OpenTelemetry, health checks and
  `IAsyncEnumerable<T>` work as they do in any modern .NET library.

## The parts, and why each is included

| Part | Why it's included | Learn it |
| --- | --- | --- |
| `Community.Zabbix.Sdk` | Manage everything in Zabbix through its API, with typed requests, LINQ queries and batches | .NET chapters [2](../sdk/02-api-client.md) to [4](../sdk/04-api-at-scale.md) and [6](../sdk/06-read-and-watch-values.md) |
| `Community.Zabbix.Wire` | Send values and discovery data, read agents and ask the server for its status, as `zabbix_sender` and `zabbix_get` do | [5. The wire client](../sdk/05-wire-client.md) |
| `Community.Zabbix.Agent` | Make your application a Zabbix agent that answers keys from your code and survives outages | [7. Agents](../sdk/07-agents.md), [8. Custom items](../sdk/08-custom-items.md), [9. Stores](../sdk/09-stores.md) |
| `Community.Zabbix.Proxy` | Run a passive agent, a proxy, a trapper or a connector endpoint inside your application | [11. Proxies](../sdk/11-proxies.md), [12. Listeners](../sdk/12-listeners.md) |
| `Community.Zabbix.Agent.Storage.EntityFrameworkCore` | Keep unsent values in a database across restarts | [9. Stores](../sdk/09-stores.md#use-the-ef-core-store) |
| `Community.Zabbix.Agent.Plugins` | Let operators add item keys from a folder, without rebuilding the application | [8. Custom items](../sdk/08-custom-items.md#load-keys-from-plugins) |
| `Community.Zabbix.Agent.DotNet` | Monitor every .NET application on a host with no code in them | [10. .NET applications](../sdk/10-dotnet-applications.md) |
| `Community.Zabbix.Testing`, `Community.Zabbix.Testing.Server` | Test code that uses the SDK without a Zabbix server | [16. Test your code](../sdk/16-testing.md) |
| `Community.Zabbix` module | Administer Zabbix from PowerShell: every API object, values, watches and configuration files | PowerShell chapters [1](../powershell/01-quickstart.md) to [5](../powershell/05-values.md) |
| `Community.Zabbix.Agent` module | Run an agent in a PowerShell session, answering keys from scriptblocks | [6. Agents](../powershell/06-agents.md) |
| `Community.Zabbix.Proxy` module | Run a proxy in a PowerShell session, and read a connector's stream | [7. Proxies and connectors](../powershell/07-proxies.md) |

Each package brings the ones it depends on. [Install](install.md) lists them with the supported .NET and PowerShell
versions.

## How the parts fit together

```mermaid
flowchart LR
    subgraph yours["Your code"]
        script["PowerShell script"]
        app[".NET application"]
    end
    subgraph parts["Community Zabbix"]
        modules["Modules"]
        sdk["Sdk<br/>API client"]
        wire["Wire<br/>protocol client"]
        agent["Agent"]
        proxy["Proxy"]
    end
    subgraph zabbix["Zabbix"]
        api["Frontend and API"]
        server["Server"]
        zagent["Agents"]
    end
    script --> modules
    app --> sdk & wire & agent & proxy
    modules --> sdk & wire & agent & proxy
    sdk -- "JSON-RPC over HTTPS" --> api
    wire -- "values, status, queue" --> server
    wire -- "reads an item" --> zagent
    agent -- "active checks, values" --> server
    proxy -- "collected data" --> server
```

Start with one part and add others when you need them. [Features](../reference/features.md) lists everything each one does.

## Where to start

- New to Zabbix: [Zabbix concepts](zabbix-concepts.md), then a [lab server](lab.md).
- Writing C#: [the .NET path](../sdk/README.md).
- Writing scripts: [the PowerShell path](../powershell/README.md).
