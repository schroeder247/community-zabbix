<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 13. Configuration

**The .NET path** · Chapter 13 of 16 · Advanced · Before this: [12. Listeners](12-listeners.md)

## Why it's included

Code is the right place for logic, not for server addresses, credentials and intervals that differ per environment.
Every client, agent, proxy and listener binds from .NET configuration, so `appsettings.json`, environment variables, user
secrets and Key Vault all work, and one host builder call registers each component from its section. The SDK can also
read an existing `zabbix_agentd.conf`, so a team can replace Zabbix's agent without rewriting its configuration.

## What it can do

| Task | Where |
| --- | --- |
| Register clients and agents from configuration with one call each | [Register from the host builder](#register-from-the-host-builder) |
| Configure servers, agents and listeners in `appsettings.json` | [Configure a server](#configure-a-server), [Configure agents and listeners](#configure-agents-and-listeners) |
| Combine a configuration document with code | [Combine a document with code](#combine-a-document-with-code) |
| Read a Zabbix agent's configuration file | [Read a Zabbix agent's configuration file](#read-a-zabbix-agents-configuration-file) |
| Get completion for every key in your editor | [Complete the keys in an editor](#complete-the-keys-in-an-editor) |
| Keep secrets out of the document | [Keep secrets out of the document](#keep-secrets-out-of-the-document) |

## Start here

Bind servers, agents, and listeners from one document: the `Zabbix` section of `appsettings.json`, environment variables, or any other
`IConfiguration` source. Each package binds the sections it builds.
[Configuration keys](../reference/configuration-keys.md) lists every key, with its type and default.

```bash
dotnet add package Community.Zabbix.Sdk --prerelease      # AddZabbixClients: the servers
dotnet add package Community.Zabbix.Wire --prerelease     # AddZabbixWireClients: the wire clients (optional)
dotnet add package Community.Zabbix.Agent --prerelease    # AddZabbixAgents: the push and active agents (optional)
dotnet add package Community.Zabbix.Proxy --prerelease    # AddZabbixProxies: the push agents with their trappers, the passive agents, and the proxies (optional)
```

`appsettings.json`, with no token in it:

```json
{
  "Logging": { "LogLevel": { "Default": "Information", "Polly": "Warning" } },
  "Zabbix": {
    "Clients": {
      "prod": {
        "Endpoint": "https://zabbix.example/",
        "Resilience": { "Retry": { "MaxRetryAttempts": 5 } }
      }
    }
  }
}
```

`Program.cs`:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Community.Zabbix;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Services.AddZabbixClients(builder.Configuration.GetSection(ZabbixConfigurationSections.Section));
builder.Logging.EnableRedaction();
builder.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());

using IHost app = builder.Build();
ZabbixClient prod = app.Services.GetRequiredService<IZabbixClientFactory>().CreateClient("prod");
Console.WriteLine(await prod.GetApiVersionAsync());
```

- The token comes from the environment (`Zabbix__Clients__prod__ApiToken`) or another secret source. See
  [Keep secrets out of the document](#keep-secrets-out-of-the-document).
- Each root also takes the whole `builder.Configuration`, and finds the `Zabbix` section in it.
- The `"Polly": "Warning"` line quiets the one `Information` line the standard resilience handler logs for every call. A failed
  attempt is still logged. The wire clients', the agents', and the proxies' pipelines log their attempts and retries at `Debug`.

An agent's builder binds a section of your own with `Bind`, and an agent you construct takes the same options through its
constructor. See [Agents](07-agents.md).

## Register from the host builder

Each component also has a door on the host builder, `IHostApplicationBuilder`. It reads the host's configuration itself, so you
name only the component:

```csharp
using Microsoft.Extensions.Hosting;
using Community.Zabbix;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.AddZabbixClient();                                  // Zabbix:Client, then ConnectionStrings:Zabbix
builder.AddZabbixClient("prod");                            // Zabbix:Clients:prod, then ConnectionStrings:prod
builder.AddZabbixPushAgent("web-01").AddMeter("Orders");    // Zabbix:PushAgents:web-01, then ConnectionStrings:web-01
```

| Door | Row | Connection string |
| --- | --- | --- |
| `AddZabbixClient()` | `Zabbix:Client` | `ConnectionStrings:Zabbix`: an absolute URL, `Endpoint=…;ApiToken=…`, or `Endpoint=…;UserName=…;Password=…` |
| `AddZabbixClient(name)` | `Zabbix:Clients:{name}` | An absolute URL, `Endpoint=…;ApiToken=…`, or `Endpoint=…;UserName=…;Password=…` |
| `AddZabbixWireClient()` | `Zabbix:WireClient` | `ConnectionStrings:ZabbixWire`: the server, `host:port`, the nodes of a cluster separated by `;` |
| `AddZabbixWireClient(name)` | `Zabbix:WireClients:{name}` | The server: `host:port`, the nodes of a cluster separated by `;` |
| `AddZabbixPushAgent(name)`, `AddZabbixActiveAgent(name)` | `Zabbix:PushAgents:{name}`, `Zabbix:ActiveAgents:{name}` | `ServerActive`, in the same spelling |
| `AddZabbixActiveProxy(name)` | `Zabbix:Proxies:{name}` | `Server`, in the same spelling |
| `AddZabbixPassiveAgent(name)`, `AddZabbixPassiveProxy(name)`, `AddZabbixListener(name)` | `Zabbix:PassiveAgents:{name}`, `Zabbix:Proxies:{name}`, `Zabbix:Listeners:{name}` | None: they listen |
| `AddZabbixConnector()`, `AddZabbixConnector(name)` | `Zabbix:Connector`, `Zabbix:Connectors:{name}` | None: Zabbix posts to it |

- `AddZabbixClient()` registers the unnamed client, which you inject as plain `ZabbixClient`. `AddZabbixClient(name)` registers a
  keyed client: the name is its key, `[FromKeyedServices("prod")] ZabbixClient`. An Aspire integration's `Add…Client(name)`
  registers the plain type instead; here the plain type is the unnamed door's.
- Each door applies three steps in order: the row, then the connection string, then the verbs you chain on the builder it returns.
  For a value two steps set, the later one wins.
- The row and the connection string are bound, not copied. A configuration reload reaches the options monitor, and each component's
  chapter says which options it applies while it runs.
- A component that connects to a server and has none fails when the host starts. The message names the row's key and the
  connection string, the two places the door looked.
- `AddZabbixClients()`, `AddZabbixWireClients()`, `AddZabbixAgents()`, `AddZabbixPassiveAgents()` and `AddZabbixProxies()`
  register every row of their sections, each through its door, so each row's connection string applies too.
  `AddZabbixClients()` also registers the unnamed client when the document has a `Zabbix:Client` row:

  ```csharp
  builder.AddZabbixClients();        // every row of Zabbix:Clients, and Zabbix:Client
  builder.AddZabbixWireClients();    // every row of Zabbix:WireClients, and Zabbix:WireClient
  builder.AddZabbixAgents();         // every row of Zabbix:PushAgents and Zabbix:ActiveAgents
  builder.AddZabbixPassiveAgents();  // every row of Zabbix:PassiveAgents, from Community.Zabbix.Proxy
  ```

- A door adds no health check, traces or metrics. Add them where you add your others, for example
  `builder.Services.AddHealthChecks().AddZabbixPushAgent("web-01")`, and `AddSource` and `AddMeter` with the names in
  `ZabbixTelemetryNames` ([Telemetry](15-telemetry.md)).
- A builder from `builder.Services` binds a path of the host's configuration with `BindConfiguration(path)`:
  `builder.Services.AddZabbixPushAgent("web-01").BindConfiguration("Zabbix:PushAgents:web-01")`. `Bind(section)` takes a section you hold.

## Choose the sections to bind

Every section is a map from a name to one row of options. A row's keys are the option properties' names, in any case.
`ZabbixConfigurationSections` holds the section names as constants.

| Section | Bound by | Options of a row |
| --- | --- | --- |
| `Zabbix:Client` | `AddZabbixClient()` on the host builder, and `AddZabbixClients` | `ZabbixClientOptions` of the unnamed client, as a named row |
| `Zabbix:Clients:{name}` | `AddZabbixClients` | `ZabbixClientOptions`, with a `Resilience` subsection in the shape of `HttpStandardResilienceOptions` |
| `Zabbix:WireClient` | `AddZabbixWireClient()` on the host builder, and `AddZabbixWireClients` | `ZabbixWireClientOptions` of the unnamed wire client, as a named row |
| `Zabbix:WireClients:{name}` | `AddZabbixWireClients` | `ZabbixWireClientOptions`: the server or proxy, the token, and the `Connection` and `Resilience` subsections |
| `Zabbix:PushAgents:{name}` | `AddZabbixAgents`, `AddZabbixProxies` | `ZabbixPushAgentOptions` |
| `Zabbix:PushAgents:{name}:Trapper` | `AddZabbixProxies` only | `ZabbixListenerOptions`: the agent's trapper listener |
| `Zabbix:ActiveAgents:{name}` | `AddZabbixAgents` only | `ZabbixActiveAgentOptions` |
| `Zabbix:PassiveAgents:{name}` | `AddZabbixPassiveAgents`, `AddZabbixProxies` | `ZabbixPassiveAgentOptions` |
| `Zabbix:ActiveAgents:{name}:Plugins`, `Zabbix:PassiveAgents:{name}:Plugins` | `AddPlugins(section)` on the agent's builder, from `Community.Zabbix.Agent.Plugins`. No document root calls it. | `Path`, `Assemblies`, and each plugin's settings under its name ([Plugins](08-custom-items.md#load-keys-from-plugins)) |
| `Zabbix:ActiveAgents:{name}:DotNetApplications`, `Zabbix:PassiveAgents:{name}:DotNetApplications` | `AddDotNetApplications(section)` on the agent's builder, from `Community.Zabbix.Agent.DotNet`. No document root calls it. | `ZabbixDotNetApplicationOptions`: `Applications`, `MaxApplications`, `MaxHistograms`, `MaxTimeSeries`, `IncludeDefaultMeters`, `MeterNames`, a `Meters` subsection, and `IncludeCommandLine` ([.NET applications](10-dotnet-applications.md#configure-it)) |
| `Zabbix:Proxies:{name}` | `AddZabbixProxies` only | `ZabbixProxyOptions`. `Mode` picks an active (the default) or a passive proxy; `HostName` is the proxy's name on the server where it is not the row's. |
| `Zabbix:Listeners:{name}` | `AddZabbixListener(name)` on the host builder only. No root registers a listener, whose answer is code. | `ZabbixListenerOptions` |
| `Zabbix:Connector`, `Zabbix:Connectors:{name}` | `AddZabbixConnector()` and `AddZabbixConnector(name)` on the host builder only | `ZabbixConnectorOptions`: `BearerToken`, `AllowedPeers`, `AllowAnonymous` ([Listeners](12-listeners.md)) |

- A root binds only its own sections and leaves the rest alone, so one document can serve several processes.
- A process that hosts active agents and listeners calls both hosting roots. One that also calls the API adds `AddZabbixClients`.
- Each root reads the names once, when you call it. A name that a configuration reload adds isn't registered.
- A wire client's row is `AddZabbixWireClient(name).Bind(row)`, so a call of the same name in code adds to it, and
  `IZabbixWireClientFactory.CreateClient(name)` returns it. See [Register it in a host](05-wire-client.md#register-it-in-a-host).

## Configure a server

```json
"prod": {
  "Endpoint": "https://zabbix.example/",
  "MaxConnectionsPerServer": 20,
  "Timeouts": { "configuration.import": "00:05:00" },
  "Resilience": {
    "Retry": { "MaxRetryAttempts": 5 },
    "TotalRequestTimeout": { "Timeout": "00:01:00" }
  }
}
```

| Key | Default | Meaning |
| --- | --- | --- |
| `Endpoint` | Required | The frontend's address, `https://zabbix.example/`, whose `api_jsonrpc.php` the client calls. Or the JSON-RPC endpoint itself, `https://zabbix.example/api_jsonrpc.php`. |
| `ApiToken` | None | The API token, a secret. Without one, a login, or a credential in code, the server is anonymous. |
| `UserName`, `Password` | None | A login (`user.login`) in place of a token. Give both. The password is a secret. |
| `FrontendUri` | The endpoint's folder | Where the web frontend is, for page links. |
| `AllowUnencryptedCredentials` | `false` | Whether a credential may go to a plain `http` endpoint on another host. |
| `MaxConnectionsPerServer` | 100 | The most connections held open to the server. 0 is the platform's default. |
| `MaxResponseContentBytes` | 16 MiB | The largest reply the client reads, configurable up to 64 MiB. All clients in the process share a 128 MiB response-buffer budget. |
| `Timeouts` | 300 seconds for imports, exports and mass changes; 100 seconds for `history.get` and `trend.get` | A deadline per API method, replacing both the attempt and the total timeout for it. A key that names no API method fails validation. See [Change retries and timeouts](02-api-client.md#change-retries-and-timeouts). |
| `WriteTimeout` | 100 seconds | The deadline of a method that changes the server and that `Timeouts` doesn't name. |
| `ApplicationName` | None | Your application's name, first in the `User-Agent` of every request, such as `inventory-sync`. One word, no spaces. |
| `Resilience` | The standard handler's | `Retry`, `AttemptTimeout`, `TotalRequestTimeout`, `CircuitBreaker`, and `RateLimiter`. See [Change retries and timeouts](02-api-client.md#change-retries-and-timeouts). |

- The options are validated when the host starts. A missing `Endpoint`, a `FrontendUri` that isn't an absolute `http` or `https` URI, a
  token holding whitespace, a credential for plain `http`, a token beside a login, half a login, a `Timeouts` key that names no API
  method, and a non-positive timeout each fail with `OptionsValidationException`. A method the SDK doesn't list takes a timeout through
  `WithTimeout(new ZabbixApiMethod("vendor.call"), timeout)`, which validation then accepts.
- The `Resilience` keys must meet the standard handler's own rules: the total timeout must exceed the attempt timeout.
- Only the `Resilience` subsection takes effect on a reload. The endpoint, token, connection cap, and per-method deadlines are read
  once, so changing them takes a restart.

## Configure agents and listeners

```json
{
  "Zabbix": {
    "PushAgents": {
      "edge-01": {
        "ServerActive": "zbx-server-01;zbx-server-02,zbx-dr",
        "Send": { "BatchSize": 250, "FlushInterval": "00:00:05" },
        "Resilience": { "Upload": { "Retry": { "MaxDelay": "00:01:00" } } },
        "Trapper": { "Port": 10051, "AllowedPeers": [ "10.0.0.0/8" ] }
      }
    },
    "ActiveAgents": {
      "web-01": {
        "ServerActive": "zbx-server-01",
        "KeyRules": [ "DenyKey=vfs.file.contents[*]" ],
        "Meters": {
          "Interval": "00:00:30",
          "HistogramStatistics": "Summary, Percentiles, Buckets",
          "Instruments": { "orders.placed": { "Tags": [ "region", "status" ] } }
        }
      }
    },
    "Proxies": {
      "proxy-01": { "Server": "zbx-server-01;zbx-server-02", "UseTrapper": true, "Trapper": { "Port": 10052, "AllowedPeers": [ "10.0.0.0/8" ] } }
    }
  }
}
```

```csharp
builder.Services.AddZabbixAgents(builder.Configuration);    // PushAgents and ActiveAgents
builder.Services.AddZabbixProxies(builder.Configuration);   // PushAgents with their Trapper, PassiveAgents, and Proxies
```

A process that hosts passive agents and no proxy binds the passive rows alone:

```csharp
builder.Services.AddZabbixAgents(builder.Configuration);           // PushAgents and ActiveAgents
builder.Services.AddZabbixPassiveAgents(builder.Configuration);    // PassiveAgents, from Community.Zabbix.Proxy
```

- **A row's name.** It's the agent's name, and its host name unless the row sets `HostName`, which binds from Zabbix's spelling,
  `Hostname`, too.
- **`ServerActive`.** `;` separates the nodes of one high-availability destination, and `,` separates one destination from another.
  In code, each `AddServerActive` adds one destination to it.
- **`AllowedPeers`.** Every listener fails closed. A trapper, passive agent, or proxy with an empty `AllowedPeers` fails validation at
  start, so you must write out "everyone" (`0.0.0.0/0,::/0`).
- **A proxy's `Server`.** One server, or the nodes of one high-availability cluster joined by `;`, as Zabbix's proxy reads its
  `Server`. A `,` fails validation at start, because a proxy reports to one server or cluster. In code, `WithServer` sets it.
- **A proxy's mode.** A row's `Mode` key, `Active` (the default) or `Passive`, chooses the class, as Zabbix's `ProxyMode` does. It's
  the row's, not an option of the proxy.
- **A proxy's listener.** It's the proxy's `Trapper` subsection, the same options a push agent's `Trapper` has. An active proxy
  opens it only when the row sets `"UseTrapper": true`, as a `Listen…` verb does in code. A passive proxy (`"Mode": "Passive"`)
  always opens it, and must also set `Version` to the server's version.
- **An agent's `Trapper`.** Without `Community.Zabbix.Proxy`, this subsection isn't bound.
- **`KeyRules`.** On an active or passive agent, these are Zabbix's `AllowKey` and `DenyKey` lines, tried in order. Rules that don't
  parse, or that allow every key, fail validation at start. The builders' `AllowKey` and `DenyKey` verbs write the same lines,
  after the document's when they follow `Bind`.
- **`IncludeBundledItems`.** The agents answer Zabbix's own keys by default, and `"IncludeBundledItems": false` leaves them out. See
  [Bundled items](../reference/bundled-items.md).
- **`Meters`.** On a push or active agent, how it reads the instruments its metrics rules enable: `Interval`,
  `MaxSeriesPerInstrument`, `HistogramStatistics`, and `Instruments` by name, each with `Tags`, `BucketBoundaries`,
  `HistogramStatistics`, and `MaxSeries`. Which meters reach the agent is Microsoft's `Metrics` section, beside `Zabbix`, under
  the agent's name as the listener's: `"Metrics": { "web-01": { "EnabledMetrics": { "Orders": true } } }`. A host loads it; other
  applications call `services.AddMetrics(metrics => metrics.AddConfiguration(section))`. See
  [Send or answer your application's metrics](07-agents.md#send-or-answer-your-applications-metrics).
- **`Resilience`.** On a push agent, an active agent, an active proxy, and a wire client, how each role retries, under `Request`,
  `Config`, or `Upload`: `Retry` with Polly's own keys (`MaxRetryAttempts`, `Delay`, `MaxDelay`, `BackoffType`, `UseJitter`), and
  `TotalTimeout`. It reloads while the component runs. A setting Polly refuses fails validation at start. See
  [Tune how an agent retries](07-agents.md#tune-how-an-agent-retries).

## Combine a document with code

```mermaid
flowchart LR
    a["appsettings.json<br/>(Zabbix:*)"] --> b["zabbix_agentd.conf<br/>(AddZabbixAgentFile)"]
    b --> c["Environment variables<br/>(Zabbix__*)"]
    c --> d["Builder code overrides<br/>(With* / Configure)"]
```

A row's name is the name of its options, the same name code registers: `AddZabbixClients` calls
`AddZabbixClient(name).Bind(row)` for each server row. Register the name again to add what a file can't hold, such as a
credential built in code, a delegating HTTP handler, an agent's polls and item handlers ([Items](08-custom-items.md)), or a
store.

```csharp
string password = builder.Configuration["ZabbixLogin:Password"]
    ?? throw new InvalidOperationException("ZabbixLogin:Password is not set.");

builder.Services.AddZabbixClients(builder.Configuration);              // prod: endpoint, resilience
builder.Services.AddZabbixClient("prod")                               // the same client, continued
    .WithCredential(ZabbixCredential.FromLogin("api-reader", password));

builder.Services.AddZabbixAgents(builder.Configuration);               // edge-01: where to send, batching
builder.Services.AddZabbixPushAgent("edge-01")                         // edge-01: what to send
    .Configure(o => o.HostName = "web-01")
    .AddPoll(new ZabbixItemKey<long>("app.requests"), TimeSpan.FromSeconds(30), () => Environment.ProcessorCount);
```

- Each binding and each verb is one step on the same named options, run in the order you registered them. For a value both set,
  the later step wins. A row's name is the agent's host name unless a step sets `HostName`.
- Because the steps are named options, `ConfigureAll` sets an option of every component of one kind, whatever its name, as one step
  in its place among the others, and `PostConfigureAll` sets it after every row and verb:

  ```csharp
  builder.Services.PostConfigureAll<ZabbixPushAgentOptions>(o => o.Send.FlushInterval = TimeSpan.FromSeconds(5));
  ```

- A credential given in code and an `ApiToken` or a login in the row are two credentials for one client, and validation refuses
  the pair.
- The unnamed client, which is also injected as plain `ZabbixClient`, has its own row, `Zabbix:Client`, beside the map of named ones.

## Read a Zabbix agent's configuration file

`AddZabbixAgentFile`, from `Community.Zabbix.Agent`, adds a `zabbix_agentd.conf` or `zabbix_agent2.conf` as a configuration source.
It writes the parameters the agents have an equivalent for into the `Zabbix:ActiveAgents:{name}` and `Zabbix:PassiveAgents:{name}`
rows, which the doors and the roots bind as any other row:

```csharp
using Microsoft.Extensions.Hosting;
using Community.Zabbix;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Configuration.AddZabbixAgentFile("/etc/zabbix/zabbix_agentd.conf", "web-01", optional: false, reloadOnChange: true);
builder.AddZabbixAgents();                  // the active row
builder.AddZabbixPassiveAgents();           // the passive row, from Community.Zabbix.Proxy
```

- The overloads are `AddIniFile`'s, each with the rows' name after the path, and `AddZabbixAgentStream(stream, name)` reads a stream.
- The active row is written when the file sets `ServerActive`, and the passive row when it sets `Server` and doesn't set
  `StartAgents=0`. Each door starts an agent only for a row that is there.
- Without `Hostname`, the rows' host is what `HostnameItem` gives, `system.hostname` by default: the machine's host name, as
  Zabbix's agent computes it.
- Sources added after it override its keys: `Zabbix__ActiveAgents__web-01__HostName` in the environment wins over the file's
  `Hostname`. A shell can't `export` a name that holds `-`:
  [Keep secrets out of the document](#keep-secrets-out-of-the-document) shows how to set one.
- A file Zabbix's agent refuses fails to load with the agent's own message.

[Start from Zabbix's agent configuration file](07-agents.md#start-from-zabbixs-agent-configuration-file) has the table of every
parameter: the key it's read into, or why it isn't read.

## Complete the keys in an editor

Each package that binds rows of the document carries a `ConfigurationSchema.json`: the keys of its rows, each key's type, the
names an enum takes, its default, and its option's summary. `Community.Zabbix.Sdk` describes the servers, `Community.Zabbix.Wire`
the wire clients, `Community.Zabbix.Agent` the push and active agents, and `Community.Zabbix.Proxy` the trappers, passive agents,
proxies, listeners and connectors. `Community.Zabbix.Agent.Plugins` and `Community.Zabbix.Agent.DotNet` describe their
subsections of an agent's row.

- Visual Studio completes the keys in `appsettings.json` and `appsettings.<environment>.json` of a project that references a
  package. The package adds its schema to the project as a `JsonSchemaSegment` item, as Aspire's integrations do, and the JSON
  editor joins the segments of every package the project references.
- Another editor that reads JSON Schema takes the file itself. It's at the root of the package in the NuGet packages folder, such
  as `~/.nuget/packages/community.zabbix.sdk/<version>/ConfigurationSchema.json`. In Visual Studio Code, add that path to the
  `json.schemas` setting with `"fileMatch": ["appsettings*.json"]`.
- The schema knows each key's type and names, not the rules the options check. A value it accepts can still fail validation
  when the host starts.

## Keep secrets out of the document

Never commit a token, password, or pre-shared key. Every key of the document has an environment variable form, with `__` for each `:`,
and any configuration source binds to the same key:

```bash
export Zabbix__Clients__prod__ApiToken="$(cat /run/secrets/zabbix-token)"   # environment variable
dotnet user-secrets set "Zabbix:Clients:prod:ApiToken" "<token>"           # user secrets, in Development
```

- `Host.CreateApplicationBuilder` reads environment variables after `appsettings.json`, so the variable wins. It reads user secrets in
  the Development environment when the project has a `UserSecretsId`.
- A row's name often holds a hyphen (`web-01`), and bash and zsh refuse to `export` a variable whose name has one
  (`not a valid identifier`). The process still reads such a variable, so hand it over with `env`, or pass the key as a
  command-line argument, which `Host.CreateApplicationBuilder(args)` reads last. In PowerShell, `${env:ConnectionStrings__web-01}`
  takes any name.

  ```bash
  env 'ConnectionStrings__web-01=zbx-server-01:10051' dotnet run        # an environment variable for this one process
  dotnet run -- --ConnectionStrings:web-01=zbx-server-01:10051          # or a command-line argument, with the key as it is
  ```
- A token is one word: a server's `ApiToken`, and a wire client's `Token` under `Zabbix:WireClients`. A token read from a file keeps
  its line end, and validation refuses whitespace, so trim it.
- The secret members (`ZabbixClientOptions.ApiToken`, `ZabbixTlsOptions.Psk`, and the session password) are marked `[ZabbixSecret]`, the
  `ZabbixDataClassifications.Secret` class. The SDK's own events never write their values.
- Turn redaction on with `builder.Logging.EnableRedaction()`, and set the SDK's redactors with
  `builder.Services.AddRedaction(redaction => redaction.SetZabbixRedactors())`: a logged value of that class is erased in every
  environment. Every package's application sets them this way ([known limitations](../reference/known-limitations.md#behaviour)).
  The two calls come with `Community.Zabbix.Sdk`; without it, add the `Microsoft.Extensions.Telemetry` and
  `Microsoft.Extensions.Compliance.Redaction` packages ([Redact logs](15-telemetry.md#redact-logs)).
- A configured secret is a string. It lives as long as the options and the configuration providers that hold it, and can't be zeroed
  ([SECURITY.md](../../SECURITY.md)).

## Try it

**Exercise 13.1: Host your agent.** Move the push agent from chapter 7 into a worker service. Bind its server from
`appsettings.json`, keep any secret it needs (a pre-shared key, if it encrypts) in user secrets, and add its health check.

<details>
<summary>Hint</summary>

See [Register from the host builder](#register-from-the-host-builder),
[Keep secrets out of the document](#keep-secrets-out-of-the-document), and
[Add a health check](07-agents.md#add-a-health-check).

</details>

<details>
<summary>Solution</summary>

`appsettings.json`:

```json
{
  "Zabbix": {
    "PushAgents": {
      "web-01": { "ServerActive": "zbx-server-01:10051" }
    }
  }
}
```

`Program.cs`:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Community.Zabbix;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

long requests = 0;                                                           // your service counts here
builder.AddZabbixPushAgent("web-01")                                         // Zabbix:PushAgents:web-01
    .AddPoll(new ZabbixItemKey<long>("app.requests"), TimeSpan.FromSeconds(30), () => Interlocked.Read(ref requests));
builder.Services.AddHealthChecks().AddZabbixPushAgent("web-01");

using IHost app = builder.Build();
await app.StartAsync();

// A worker has no endpoint to ask, so read the checks once and print them. A web application maps them with MapHealthChecks.
HealthReport report = await app.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
foreach ((string name, HealthReportEntry entry) in report.Entries)
    Console.WriteLine($"{name}: {entry.Status} {entry.Description}");

await app.WaitForShutdownAsync();
```

Create the project with `dotnet new worker`, add `Community.Zabbix.Agent`, and run it. Against the lab, the row's `ServerActive`
is `localhost:10051`.

```text
zabbix-push-agent-web-01: Healthy web-01: 0 delivered, 0 stored
```

The door reads the server from the row, so changing it needs no rebuild. The health check reports
`zabbix-push-agent-web-01: Healthy` with what the agent delivered and holds. An agent that encrypts takes its key from
`Zabbix:PushAgents:web-01:Connection:Tls:Psk`: set it with `dotnet user-secrets set`, never in the file
([TLS and PSK](14-tls-and-psk.md)).

</details>

## Check yourself

- No secret is in your source or your configuration files.
- You can change a server's address without rebuilding.

## Next

[14. TLS and PSK](14-tls-and-psk.md): encrypt every Zabbix protocol connection.

Related:

- [The API client](02-api-client.md): what each server option and the resilience pipeline do.
- [Agents](07-agents.md), [Proxies](11-proxies.md), and [Listeners](12-listeners.md): the options of each hosting row.
- [TLS and PSK](14-tls-and-psk.md): the `Connection:Tls` and listener TLS keys.
- [Telemetry](15-telemetry.md): the redaction policy and the log categories.
- [Get started with the SDK](01-quickstart.md): a server bound from `appsettings.json` in a whole program.
- The [WorkerService sample](../../samples/README.md).
