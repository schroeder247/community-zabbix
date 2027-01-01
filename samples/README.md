<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Samples

Small programs that use the SDK, one task each. They build with the solution, so they stay current. Every sample's README has
the same sections: what the sample shows, its prerequisites, how to run it, the output to expect, what to look at on the server,
how to clean up, and what to read next.

| Sample | What it shows | Entry point | Needs |
| --- | --- | --- | --- |
| [LabSetup](https://github.com/schroeder247/community-zabbix/tree/main/samples/LabSetup) | Create on a lab server the hosts, items, trigger and proxies the other samples report to, and delete them again with `--cleanup` | `Hosts.CreateAsync`, `Items.CreateAsync`, `Proxies.CreateAsync` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; `--address` for the objects the server connects to |
| [GettingStarted](https://github.com/schroeder247/community-zabbix/tree/main/samples/GettingStarted) | The whole program from [1. Your first program](../docs/sdk/01-quickstart.md): create a host, send a value, read it back, and clean up | `new ZabbixClient`, `new ZabbixWireClient` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`, `ZABBIX_SERVER`, or the same as arguments |
| [QueryApi](https://github.com/schroeder247/community-zabbix/tree/main/samples/QueryApi) | List hosts and read their latest values through the API | `new ZabbixClient`; `ZabbixClient.CreateBuilder` with `WithProxy` | `ZABBIX_URL`, `ZABBIX_API_TOKEN` |
| [DatabaseExplorer](https://github.com/schroeder247/community-zabbix/tree/main/samples/DatabaseExplorer) | Read the server's own database through EF Core, from C# and from PowerShell: the largest tables, the busiest and the silent items, the noisiest triggers, and what waits in an agent's store | `ZabbixDatabase`, an EF Core `DbContext` | `ZABBIX_DATABASE`, a PostgreSQL connection string; its own `create-reader.sql` |
| [ProvisionHosts](https://github.com/schroeder247/community-zabbix/tree/main/samples/ProvisionHosts) | Create hosts from a CSV file, with their group, agent interface and template, skipping the ones that exist | `Hosts.CreateAsync`, `Hosts.ByName(name).ExistsAsync`, `Templates.GetByNameAsync(name)` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; its own `hosts.csv`, or a file as an argument |
| [CopyHosts](https://github.com/schroeder247/community-zabbix/tree/main/samples/CopyHosts) | Work on many objects: read hosts page by page, copy them as one configuration document, write it without its secrets, check the copies in one request, and store values with their own clocks | `Hosts.EnumerateAsync`, `Configuration.ExportDocumentAsync`, `CreateBatch`, `History.PushAsync` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; LabSetup's hosts |
| [MaintenanceWindow](https://github.com/schroeder247/community-zabbix/tree/main/samples/MaintenanceWindow) | Put a host group in maintenance for a few hours, and list the active maintenance periods | `Maintenances.CreateAsync` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; a group name as an argument |
| [TriageProblems](https://github.com/schroeder247/community-zabbix/tree/main/samples/TriageProblems) | List open, unacknowledged problems of high severity or worse with links to their pages in the web frontend, and acknowledge them with a message | `Problems.ListAsync`, `ZabbixFrontend.UriFor`, `Events.AcknowledgeAsync` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`; `--ack` to acknowledge |
| [WatchValues](https://github.com/schroeder247/community-zabbix/tree/main/samples/WatchValues) | Print each new value of a host group | `new ZabbixClient` | `ZABBIX_URL`, `ZABBIX_API_TOKEN` |
| [SendValues](https://github.com/schroeder247/community-zabbix/tree/main/samples/SendValues) | Send a value to a trapper item | `new ZabbixWireClient` | `ZABBIX_SERVER`; LabSetup's host |
| [ReadAgentItem](https://github.com/schroeder247/community-zabbix/tree/main/samples/ReadAgentItem) | Read an item from an agent | `new ZabbixWireClient` | An agent, such as the lab's |
| [AskServer](https://github.com/schroeder247/community-zabbix/tree/main/samples/AskServer) | Ask a server for its status and queue | `ZabbixWireClient.CreateBuilder` | `ZABBIX_SERVER`, `ZABBIX_API_TOKEN` |
| [PushAgent](https://github.com/schroeder247/community-zabbix/tree/main/samples/PushAgent) | Sample a value on a schedule and send it, and with `--keep` carry unsent values through an outage and a restart | `ZabbixPushAgent.CreateBuilder`, `UseHybridStore` | `ZABBIX_SERVER`; LabSetup's host |
| [ActiveAgent](https://github.com/schroeder247/community-zabbix/tree/main/samples/ActiveAgent) | Answer your own item keys in active checks, with the settings of Zabbix's agent configuration file when one is given | `ZabbixActiveAgent.CreateBuilder`, `AddZabbixAgentFile` | `ZABBIX_SERVER` or `ZABBIX_AGENT_CONF`; LabSetup's host |
| [AppMetrics](https://github.com/schroeder247/community-zabbix/tree/main/samples/AppMetrics) | Answer an application's histogram, its discovery rows, and a discovery item of its own in active checks | `ZabbixActiveAgent.CreateBuilder`, `AddMeter` | `ZABBIX_SERVER`; LabSetup's host |
| [PassiveAgent](https://github.com/schroeder247/community-zabbix/tree/main/samples/PassiveAgent) | Answer the server's polls | `ZabbixPassiveAgent.CreateBuilder` | Nothing; for the server to poll it, LabSetup's host with `--address` |
| [ItemPlugin](https://github.com/schroeder247/community-zabbix/tree/main/samples/ItemPlugin) | A plugin an agent loads from a folder, and the provider inside it | `ZabbixPluginEntry` | No server |
| [WorkerService](https://github.com/schroeder247/community-zabbix/tree/main/samples/WorkerService) | Named clients and a hosted agent bound from `appsettings.json`, and their traces and metrics sent to an OpenTelemetry collector | `services.AddZabbixClients`, `AddZabbixAgents`, `AddZabbixActiveAgent`, `UseOtlpExporter` | `Zabbix__Clients__prod__ApiToken`; LabSetup's host; for the export, `OTEL_EXPORTER_OTLP_ENDPOINT` |
| [PushWorker](https://github.com/schroeder247/community-zabbix/tree/main/samples/PushWorker) | A worker service whose push agent sends the application's meter, its health checks and an item of its own | `builder.AddZabbixPushAgent`, `AddHealthReports` | The lab server; LabSetup's host |
| [MinimalApi](https://github.com/schroeder247/community-zabbix/tree/main/samples/MinimalApi) | An ASP.NET Core application: a keyed client from configuration in an endpoint, a connector's events handled by a service, and the client's health check | `builder.AddZabbixClient`, `builder.AddZabbixConnector`, `MapZabbixConnector` | `Zabbix__Clients__prod__ApiToken` |
| [ClientTests](https://github.com/schroeder247/community-zabbix/tree/main/samples/ClientTests) | Tests of code that uses the SDK, with no Zabbix server and no mocking library: the fakes of `Community.Zabbix.Testing` and `Community.Zabbix.Testing.Server` | `FakeZabbixApi`, `FakeZabbixServer` | No server |
| [CustomProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/CustomProxy) | An active proxy of your own: it discovers sites from its inventory, checks each on its interval, and uploads the values | `ZabbixActiveProxy.CreateBuilder` | `ZABBIX_URL`, `ZABBIX_API_TOKEN`, `ZABBIX_SERVER`; its own `--setup` |
| [PowerShellProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/PowerShellProxy) | The same proxy as a PowerShell session | `Start-ZbxActiveProxy` | The modules `Community.Zabbix` and `Community.Zabbix.Proxy`; its own `-Setup` |
| [ProxyHost](https://github.com/schroeder247/community-zabbix/tree/main/samples/ProxyHost) | A worker service with an active proxy for a site's agents, and an intake listener whose values a wire client sends on | `builder.AddZabbixActiveProxy`, `builder.AddZabbixListener`, `builder.AddZabbixWireClient` | The lab server; LabSetup's proxy and hosts |
| [BlazorConsole](https://github.com/schroeder247/community-zabbix/tree/main/samples/BlazorConsole) | A web page that runs and manages agents and proxies: add, change, start and stop them, read their items, and watch what they deliver | `CreateBuilder` of each agent and proxy, `Status`, `Items` | The lab server; LabSetup's hosts and proxy |
| [PassiveProxyHost](https://github.com/schroeder247/community-zabbix/tree/main/samples/PassiveProxyHost) | A worker service with a passive proxy, which the server connects to, a SQLite store for its values, and a service that answers the server's tasks | `builder.AddZabbixPassiveProxy`, `UseEntityFrameworkStore`, `OnTask` | The lab server; LabSetup's proxy with `--address` |
| [RelayHost](https://github.com/schroeder247/community-zabbix/tree/main/samples/RelayHost) | A worker service that relays senders' values to the server and keeps them while the server is away | `builder.AddZabbixPushAgent`, `WithTrapper` | The lab server; LabSetup's host |
| [PerfCounters](https://github.com/schroeder247/community-zabbix/tree/main/samples/PerfCounters) | Answer Windows performance counters: a category's instances as discovery rows, and every counter of every instance as one JSON document | `ZabbixPassiveAgent.CreateBuilder` | Windows |
| [WindowsServices](https://github.com/schroeder247/community-zabbix/tree/main/samples/WindowsServices) | Answer Windows services as discovery rows and states, and restart a listed service when Zabbix runs a remote command, held to the rules in its README | `ZabbixPassiveAgent.CreateBuilder` | Windows; a pre-shared key for restarts |
| [WindowsHostDiscovery](https://github.com/schroeder247/community-zabbix/tree/main/samples/WindowsHostDiscovery) | A Windows service that keeps hosts in step with Active Directory: it creates, renames, regroups, disables and enables them as computers change | `builder.AddZabbixClient`, `Hosts.CreateAsync`, `Hosts.UpdateAsync` | `Zabbix__Client__ApiToken`; for the service, Windows in a domain. Without one, its own `computers.json` on any system |
| [WmiQueries](https://github.com/schroeder247/community-zabbix/tree/main/samples/WmiQueries) | Answer named WMI queries, on this machine or another, as JSON and discovery rows | `ZabbixPassiveAgent.CreateBuilder` | Windows; `queries.json` |
| [LdapDirectory](https://github.com/schroeder247/community-zabbix/tree/main/samples/LdapDirectory) | Answer a directory's named searches as counts and discovery rows on every system, and Active Directory's replication failures on Windows | `ZabbixPassiveAgent.CreateBuilder` | A directory and `searches.json`; OpenLDAP's libldap on Linux |

## Run a sample

Every sample runs against the [lab server](../docs/start/lab.md) with the three variables that page sets, `ZABBIX_URL`,
`ZABBIX_API_TOKEN` and `ZABBIX_SERVER`, and each README names the ones its sample reads. Start a sample from the repository
root:

```bash
dotnet run --project samples/LabSetup        # once: the hosts, items, trigger and proxy the samples report to
dotnet run --project samples/SendValues      # processed 1, failed 0 of 1
```

- **What must be on the server.** The samples never change the objects a server comes with. Those that report to a host or a
  proxy use the ones [LabSetup](https://github.com/schroeder247/community-zabbix/tree/main/samples/LabSetup) creates, all named
  `sample-` and a role in the host group `SDK samples`, and `dotnet run --project samples/LabSetup -- --cleanup` deletes them.
  Run it again at any time: it creates only what is missing. A sample that creates objects of its own deletes them when it ends,
  or has a `--cleanup` argument.
- **What a sample prints.** Each sample prints what it does and what happened, and a missing variable or argument gets a usage
  message that names it, with exit code 2. A failure is a message that says what failed, with exit code 1.
- **The samples with a host.** WorkerService, PushWorker, MinimalApi, BlazorConsole, ProxyHost, PassiveProxyHost,
  RelayHost and WindowsHostDiscovery read `appsettings.json`, whose addresses stand for a production server's. `dotnet run`
  starts them in the Development environment, where `appsettings.Development.json` puts the lab's addresses in their place
  and gives the listeners ports the lab's server doesn't hold. The API token is the one setting no file has, and BlazorConsole
  needs none: `export Zabbix__Clients__prod__ApiToken="$ZABBIX_API_TOKEN"`.
- **The runtime.** The samples target .NET 10, the long-term support release, as an application of your own would. The
  repository builds with the .NET 11 SDK, which brings the .NET 11 runtime alone, so `samples/Directory.Build.props` sets
  `RollForward` to `Major`: a sample runs on .NET 10 where it is installed, and on .NET 11 otherwise.
- **Another server than the lab.** Run the samples that change objects against a server you may change. Give LabSetup's
  `--address` the address the server reaches your machine at, and for the samples with a host, set the addresses in
  `appsettings.Development.json` or in the environment.

The samples reference the projects in this repository. In your own application, add the packages instead, as
[Install](../docs/start/install.md) shows.

## Single-file programs

[SingleFile](https://github.com/schroeder247/community-zabbix/tree/main/samples/SingleFile) holds programs of one C# file each,
which `dotnet run` builds and runs with no project: list hosts, send a value, watch a group, answer a key as an active agent,
and load a plugin. They're the quickest way to try the SDK, and in [a codespace](../docs/start/lab.md#use-a-codespace) each runs
with no more than LabSetup's host.

```bash
dotnet run samples/SingleFile/ListHosts.cs
```

## Samples for one system

PerfCounters, WindowsServices and WmiQueries call Windows' own APIs, from packages whose `net10.0` build throws elsewhere. They
build on every system: their Windows types carry `[SupportedOSPlatform("windows")]`, and each `Program.cs` first checks that it
runs on Windows. Without that check the build fails on every system, with the platform analyzer's error:

```text
CA1416: This call site is reachable on all platforms. 'CounterItems' is only supported on: 'windows'.
```

LdapDirectory runs everywhere and lists its keys everywhere. Its Windows-only key answers, on another system, which system it's
answered on: "Answered on Windows only; this agent runs on Linux (x64)."
[Items](../docs/sdk/08-custom-items.md#keys-for-one-platform) describes both patterns.

These samples answer keys of their own. Zabbix's own `perf_counter`, `service.*` and `wmi.*` keys are planned for the
`Community.Zabbix.Agent.Windows` and `Community.Zabbix.Agent.Wmi` packages
([ADR 0015](../docs/adr/0015-dotnet-measures-as-items.md)).

Provided "as is", without warranty of any kind: use at your own risk.
