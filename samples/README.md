<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Samples

Small programs that use the SDK, one task each. They build with the solution, so they stay current. Each has a README that
says what it shows, how to run it, and what to read next.

| Sample | What it shows | Entry point | Needs |
| --- | --- | --- | --- |
| [GettingStarted](https://github.com/schroeder247/community-zabbix/tree/main/samples/GettingStarted) | The whole program from [Get started](../docs/sdk/01-quickstart.md): create a host, send a value, read it back, and clean up | `new ZabbixClient`, `new ZabbixWireClient` | A lab server, and its address and token as arguments |
| [QueryApi](https://github.com/schroeder247/community-zabbix/tree/main/samples/QueryApi) | List hosts and read their latest values through the API | `new ZabbixClient`; `ZabbixClient.CreateBuilder` with `WithProxy` | `ZABBIX_URL`, `ZABBIX_API_TOKEN` |
| [ProvisionHosts](https://github.com/schroeder247/community-zabbix/tree/main/samples/ProvisionHosts) | Create hosts from a CSV file, with their group, agent interface and template, skipping the ones that exist | `Hosts.CreateAsync`, `Hosts[name].ExistsAsync`, `Templates[name]` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`, and a CSV file as an argument |
| [MaintenanceWindow](https://github.com/schroeder247/community-zabbix/tree/main/samples/MaintenanceWindow) | Put a host group in maintenance for a few hours, and list the active maintenance periods | `Maintenances.CreateAsync` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; a group name and hours as arguments |
| [TriageProblems](https://github.com/schroeder247/community-zabbix/tree/main/samples/TriageProblems) | List open, unacknowledged problems of high severity or worse, and acknowledge them with a message | `Problems.GetAsync`, `Events.AcknowledgeAsync` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; `--ack` to acknowledge |
| [WatchValues](https://github.com/schroeder247/community-zabbix/tree/main/samples/WatchValues) | Print each new value of a host group | `new ZabbixClient` | `ZABBIX_URL`, `ZABBIX_API_TOKEN` |
| [SendValues](https://github.com/schroeder247/community-zabbix/tree/main/samples/SendValues) | Send a value to a trapper item | `new ZabbixWireClient` | `ZABBIX_SERVER` |
| [ReadAgentItem](https://github.com/schroeder247/community-zabbix/tree/main/samples/ReadAgentItem) | Read an item from an agent | `new ZabbixWireClient` | An agent, as an argument |
| [AskServer](https://github.com/schroeder247/community-zabbix/tree/main/samples/AskServer) | Ask a server for its status and queue | `ZabbixWireClient.CreateBuilder` | `ZABBIX_SERVER`, `ZABBIX_API_TOKEN`; for a server not on this machine, its trapper's certificate in `ZABBIX_TLS_CERT_FILE`, `ZABBIX_TLS_KEY_FILE` and `ZABBIX_TLS_CA_FILE`, since the token never goes in clear |
| [PushAgent](https://github.com/schroeder247/community-zabbix/tree/main/samples/PushAgent) | Sample a value on a schedule and send it | `ZabbixPushAgent.CreateBuilder` | `ZABBIX_SERVER` |
| [ActiveAgent](https://github.com/schroeder247/community-zabbix/tree/main/samples/ActiveAgent) | Answer your own item keys in active checks, with the settings of Zabbix's agent configuration file when one is given | `ZabbixActiveAgent.CreateBuilder`, `AddZabbixAgentFile` | `ZABBIX_SERVER`, or `ZABBIX_AGENT_CONF` naming a `zabbix_agentd.conf` |
| [AppMetrics](https://github.com/schroeder247/community-zabbix/tree/main/samples/AppMetrics) | Answer an application's histogram, its discovery rows, and a discovery item of its own in active checks | `ZabbixActiveAgent.CreateBuilder` | `ZABBIX_SERVER` |
| [PassiveAgent](https://github.com/schroeder247/community-zabbix/tree/main/samples/PassiveAgent) | Answer the server's polls | `ZabbixPassiveAgent.CreateBuilder` | Nothing |
| [ItemPlugin](https://github.com/schroeder247/community-zabbix/tree/main/samples/ItemPlugin) | A plugin an agent loads from a folder, and the provider inside it | `ZabbixPluginEntry` | An agent to load it |
| [WorkerService](https://github.com/schroeder247/community-zabbix/tree/main/samples/WorkerService) | Named clients and a hosted agent bound from `appsettings.json` | `services.AddZabbixClients`, `AddZabbixAgents`, `AddZabbixActiveAgent` | `Zabbix__Clients__prod__ApiToken` |
| [PushWorker](https://github.com/schroeder247/community-zabbix/tree/main/samples/PushWorker) | A worker service whose push agent, registered by the host builder's door, sends the application's meter and an item of its own | `builder.AddZabbixPushAgent` | `ConnectionStrings__web-01`, or the server in `appsettings.json` |
| [MinimalApi](https://github.com/schroeder247/community-zabbix/tree/main/samples/MinimalApi) | An ASP.NET Core application: a keyed client from configuration injected into an endpoint, a connector's events handled by a service, and the client's health check at `/healthz` | `builder.AddZabbixClient`, `builder.AddZabbixConnector`, `MapZabbixConnector` | `Zabbix__Clients__prod__ApiToken`, or `ConnectionStrings__prod` as `Endpoint=…;ApiToken=…` |
| [ClientTests](https://github.com/schroeder247/community-zabbix/tree/main/samples/ClientTests) | Tests of code that uses the SDK, with no Zabbix server and no mocking library: the API client faked by subclass and over `FakeZabbixApi` (Community.Zabbix.Testing), the wire client over an exchange, and a push agent against `FakeZabbixServer` (Community.Zabbix.Testing.Server) and a loopback listener on a fake clock, its logs and meters read by the test. See [Test code that uses the SDK](../docs/sdk/16-testing.md) | `FakeZabbixApi`, `FakeZabbixServer`, `UseFakeApi` | Nothing: `dotnet test --project samples/ClientTests` |
| [PerfCounters](https://github.com/schroeder247/community-zabbix/tree/main/samples/PerfCounters) | Answer Windows performance counters: a category's instances as discovery rows, and every counter of every instance as one JSON document for dependent items | `ZabbixPassiveAgent.CreateBuilder` | Windows; `ZABBIX_SERVER`; an item timeout of 5 s |
| [WindowsServices](https://github.com/schroeder247/community-zabbix/tree/main/samples/WindowsServices) | Answer Windows services as discovery rows and states, and restart a listed service when Zabbix runs a remote command, held to the rules in its [README](https://github.com/schroeder247/community-zabbix/tree/main/samples/WindowsServices) | `ZabbixPassiveAgent.CreateBuilder` | Windows; `ZABBIX_SERVER`; for restarts, `ZABBIX_RESTARTABLE_SERVICES` and the host's pre-shared key |
| [WmiQueries](https://github.com/schroeder247/community-zabbix/tree/main/samples/WmiQueries) | Answer named WMI queries, on this machine or another, as JSON and discovery rows: IIS's worker processes by application pool, a DNS server's zones | `ZabbixPassiveAgent.CreateBuilder` | Windows; `ZABBIX_SERVER`; `queries.json` |
| [LdapDirectory](https://github.com/schroeder247/community-zabbix/tree/main/samples/LdapDirectory) | Answer a directory's named searches as counts and discovery rows on every system, and Active Directory's replication failures on Windows | `ZabbixPassiveAgent.CreateBuilder` | `ZABBIX_SERVER`; a directory and `searches.json`; OpenLDAP's libldap on Linux |
| [CustomProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/CustomProxy) | An active proxy of your own: it discovers sites from its inventory, checks each on its interval, and uploads the values | `ZabbixActiveProxy.CreateBuilder`, `new ZabbixClient` | `ZABBIX_URL` and `ZABBIX_API_TOKEN` for `--setup`, then `ZABBIX_SERVER` |
| [ProxyHost](https://github.com/schroeder247/community-zabbix/tree/main/samples/ProxyHost) | A worker service with an active proxy for a site's agents, and an intake listener whose values a wire client sends on through the send loop, each registered by its door on the host builder and set up from `appsettings.json` | `builder.AddZabbixActiveProxy`, `builder.AddZabbixListener`, `builder.AddZabbixWireClient`, `DrainAsync` | `ConnectionStrings__site-01` and `ConnectionStrings__upstream`, or the servers in `appsettings.json` |
| [PassiveProxyHost](https://github.com/schroeder247/community-zabbix/tree/main/samples/PassiveProxyHost) | A worker service with a passive proxy, which the server connects to: the values its site sends it are kept in a SQLite database until the server takes them, and a service from the container answers the server's tasks | `builder.AddZabbixPassiveProxy`, `UseEntityFrameworkStore`, `OnTask` | The proxy in the server's configuration as a passive proxy at this machine's address, and the server's version and address in `appsettings.json` |
| [RelayHost](https://github.com/schroeder247/community-zabbix/tree/main/samples/RelayHost) | A worker service that relays senders' values to the server: a push agent's trapper takes them, and the agent's store keeps them until the server has them | `builder.AddZabbixPushAgent`, `WithTrapper` | `ConnectionStrings__relay`, or the server in `appsettings.json`; the senders' addresses in its `Trapper` |
| [PowerShellProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/PowerShellProxy) | The same proxy as a PowerShell session | `Start-ZbxActiveProxy` | The modules `Community.Zabbix` and `Community.Zabbix.Proxy`, and a connection |

To run one, set what it needs and start it from the repository root:

```bash
export ZABBIX_SERVER=zbx-server-01
dotnet run --project samples/SendValues
```

The samples reference the projects in this repository. In your own application, add the packages instead, as
[Install](../docs/start/install.md) shows.

## Single-file programs

[SingleFile](https://github.com/schroeder247/community-zabbix/tree/main/samples/SingleFile) holds programs of one C# file each,
which `dotnet run` builds and runs with no project: list hosts, send a value, watch a group, and answer a key as an active
agent. They're the quickest way to try the SDK, and in [a codespace](../docs/start/lab.md#use-a-codespace) each runs as it is.

```bash
dotnet run samples/SingleFile/ListHosts.cs
```

## Samples for one system

PerfCounters, WindowsServices and WmiQueries call Windows' own APIs, from packages whose `net10.0` build throws elsewhere.
They build on every system: their Windows types carry `[SupportedOSPlatform("windows")]`, and each `Program.cs` first checks
that it runs on Windows. Without that check the build fails on every system, with the platform analyzer's error:

```text
CA1416: This call site is reachable on all platforms. 'CounterItems' is only supported on: 'windows'.
```

LdapDirectory runs everywhere and lists its keys everywhere. Its Windows-only key answers, on another system, which system it's
answered on: "Answered on Windows only; this agent runs on Linux (x64)." [Items](../docs/sdk/08-custom-items.md#keys-for-one-platform)
describes both patterns.

These samples answer keys of their own. Zabbix's own `perf_counter`, `service.*` and `wmi.*` keys are planned for the
`Community.Zabbix.Agent.Windows` and `Community.Zabbix.Agent.Wmi` packages
([ADR 0015](../docs/adr/0015-dotnet-measures-as-items.md)).

Provided "as is", without warranty of any kind: use at your own risk.
