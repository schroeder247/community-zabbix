# Community.Zabbix.Agent.DotNet

The .NET applications on an agent's host as Zabbix items, for agents built with the Community Zabbix SDK, as Zabbix's Java
gateway monitors JVMs: no code in the applications. The agent finds each .NET process by its diagnostics port, reads the
runtime's counters and the meters the process publishes over that local port, and answers seven keys for each, its
own process included, which it reads in-process. A runtime before .NET 9 publishes event counters rather than the
`System.Runtime` meter; the agent maps them to the .NET 9 instruments, so one template reads every runtime from .NET 6.

```shell
dotnet add package Community.Zabbix.Agent.DotNet
```

```csharp
using Community.Zabbix;

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddDotNetApplications("orders-*", "billing")              // and the agent's own process
    .ConfigureDotNetApplications(dotnet => dotnet.MeterNames.Add("Orders"))
    .Build();
await agent.StartAsync();
```

| Key | Answer |
| --- | --- |
| `dotnet.app.discovery` | A row per application: `{#DOTNET.APP}`, `{#DOTNET.PID}`, `{#DOTNET.RUNTIME}` |
| `dotnet.app.metrics[app]` | Every measure as JSON, the master of a template's dependent items |
| `dotnet.app.info[app]` | The process, its runtime and its session as JSON |
| `dotnet.app.running[app]` | `1` while an application of that name runs, `0` once it has gone |
| `dotnet.app.get[apps,excluded,meter…]` | Every application whose name matches, with its instruments of the named meters, as a JSON array |
| `dotnet.metric[app,instrument,tag…]` | One measure: `dotnet.metric[orders-api,dotnet.gc.collections,gen0]` |
| `dotnet.metric.discovery[app,instrument,rows]` | A row per series of an instrument |

An application is named by its `OTEL_SERVICE_NAME`, else its entry assembly; an empty application parameter names the
agent's own process. Its session starts with the first key that names it and ends when its process exits or no key has
named it for an hour. Until the session's first values, its keys answer no value, so Zabbix keeps their items supported;
`zabbix_get` prints that as `ZBX_NODATA`, or as not supported when it asks in the classic form (`-P plaintext`), which has no
way to say no value. `AddDotNetApplications(configuration.GetSection("Zabbix:ActiveAgents:web-01:DotNetApplications"))`
reads the same settings from a file, and the passive agent takes the same verbs.

- **The account.** A diagnostics port admits its process's own account and the super-user: run the agent as the
  applications' account, or as root or LocalSystem. On macOS the temporary directory is per user, so an agent sees the
  applications that share its own. In a container, the agent's sidecar shares the application's `/tmp`.
- **Trust.** The agent trusts every process whose diagnostics port it can open, for the names it gives and for the values
  it reports. Anyone who can write to the temporary directory can make a socket of a runtime's name, so the agent leaves
  out links and files that can't be sockets, and uses a socket only when the process at its other end is the one its name
  gives, on Linux and macOS (event 8007). On Linux it also reads a sidecar's application, which its PID namespace can't see:
  the shared directory is the boundary there. On Windows it uses a pipe only when the process that serves it is the one
  the port's name gives, as Windows records it (event 8007): anyone who may create a pipe can create one of a runtime's
  name. A session keeps at most `MaxTimeSeries` series and as many instruments, and 64 event counters (event 8205). On a
  host with other accounts and a shared `/tmp`, run the agent as the applications' account, and narrow it with the
  `Applications` filter.
- **Read-only, and on its own connections.** No key takes a dump or a trace, starts a profiler, or changes an application.
  Every command the agent sends to a port is the package's own, written from the protocol's documentation: the process's
  facts, its environment, and a session's start and stop. Microsoft's diagnostics client, which TraceEvent brings, is a
  banned symbol in the package. Ports are found by their documented names and connected to by their exact path, so a
  dotnet-dsrouter endpoint is never chosen.
- **Identification only.** On Windows a port is a named pipe, and anyone can create a pipe of a runtime's name. The agent
  opens every pipe at the identification level, so its server can learn which account connected but never act as it, even
  when the agent runs as LocalSystem.
- **Secrets.** The agent decodes one variable of a process's environment, `OTEL_SERVICE_NAME`; the runtime sends the whole
  environment block over the local port, and the agent reads past every other entry without keeping it. A command line is
  reported only with `IncludeCommandLine`. An error a runtime reports is logged as a peer's text, redacted by default.
- **Other tools.** From .NET 8 the metrics session is shared with dotnet-counters and dotnet-monitor when their settings
  match the agent's (`--refresh-interval 10 --maxHistograms 20 --maxTimeSeries 1000` by default, the agent's `MaxHistograms`
  and `MaxTimeSeries`); when they don't, the agent reads what the other tool's session publishes.
- **Native AOT.** The package's verbs carry `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]` (see note below).
  TraceEvent's Windows-only native libraries don't flow into an application that references the package.

Zabbix templates read the keys, in Zabbix's 7.0 export format: ".NET applications by SDK agent" and its active twin for the
runtime ([templates/dotnet-applications](https://github.com/schroeder247/community-zabbix/tree/main/templates/dotnet-applications)),
and "ASP.NET Core by SDK agent" and its active twin for ASP.NET Core's requests, routes and Kestrel
([templates/aspnetcore](https://github.com/schroeder247/community-zabbix/tree/main/templates/aspnetcore)), each in every release's
assets. [The .NET applications chapter](https://github.com/schroeder247/community-zabbix/blob/main/docs/sdk/10-dotnet-applications.md) gives the
templates' items, triggers and macros, the JSON and its JSONPaths, and what each runtime gives.

Requires .NET 10 or .NET 11 (`net10.0`, `net11.0`) for the agent; reads applications on .NET 6 and later. Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: not compatible, because TraceEvent, which it reads applications with, is neither trimmable nor AOT-compatible. An application that leaves this package out stays compatible.

Documentation: [.NET applications](https://schroeder247.github.io/community-zabbix/docs/sdk/10-dotnet-applications.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
