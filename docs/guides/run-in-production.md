<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Run a service in production

One .NET service reads Zabbix through the API, records each release with one value, and sends its own metrics without losing
them when the server or the service restarts. This guide puts those parts in one program and deploys it in a container.

## Why do it this way

Each part is easy alone. What fails in production is between them: a container killed before the last values left, a health check
that restarts the service because Zabbix is down, a full store that nobody sees.

Use less when less will do. A job that runs and ends needs [the wire client](../sdk/05-wire-client.md) alone. A service whose
metrics already go to an OpenTelemetry collector may need no agent.

## How it works

```mermaid
flowchart LR
    subgraph service["Your service"]
        api["API client"]
        wire["Wire client"]
        metrics["Your metrics"] --> store[("Hybrid store")] --> agent["Push agent"]
    end
    api -- "HTTPS" --> frontend["Zabbix frontend"]
    wire -- "one value, answered at once" --> server["Zabbix server"]
    agent -- "batches, retried until taken" --> server
    service -- "OTLP" --> collector["Collector"]
```

| Part | Use it for | When Zabbix is away |
| --- | --- | --- |
| API client | Reading and changing what Zabbix holds | A call fails after its retries |
| Wire client | A value whose answer you need | A call fails after its retries |
| Push agent | A steady flow of values | Values wait in the store |

The hybrid store keeps values in memory and moves them to disk when they pile up and when the service stops. A process that's
killed loses what only memory held. [Choose a store](../sdk/09-stores.md#choose-a-store) compares it with the file store, which
writes every value to disk first.

## Before you start

You need the [lab server](../start/lab.md) or another you may change, with `ZABBIX_URL` and `ZABBIX_API_TOKEN` set as
[the lab page shows](../start/lab.md#point-the-samples-and-scripts-at-it). Create the host and its items once:

```csharp
using System.Net;
using Community.Zabbix;

await using var zabbix = new ZabbixClient(Environment.GetEnvironmentVariable("ZABBIX_URL")!, Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixHostGroupId groupId = await zabbix.HostGroups.CreateAsync("Orders service");
await zabbix.Hosts.CreateAsync("orders-01", [groupId]);
ZabbixPeer[] anyone = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")];                    // a lab server only
await zabbix.Hosts.ByName("orders-01").Items.CreateAsync(new ZabbixItemKey<long>("orders.placed"), ZabbixItemType.Trapper, item => item.TrapperHosts = anyone);
await zabbix.Hosts.ByName("orders-01").Items.CreateAsync(new ZabbixItemKey<long>("app.memory"), ZabbixItemType.Trapper, item => item.TrapperHosts = anyone);
await zabbix.Hosts.ByName("orders-01").Items.CreateAsync(new ZabbixItemKey<string>("app.release"), ZabbixItemType.Trapper, item => item.TrapperHosts = anyone);
```

## Write the service

Create it with `dotnet new web -n OrdersService`, and add the packages:

```bash
dotnet add package Community.Zabbix.Sdk --prerelease
dotnet add package Community.Zabbix.Agent --prerelease
dotnet add package OpenTelemetry.Extensions.Hosting
dotnet add package OpenTelemetry.Exporter.OpenTelemetryProtocol
```

`Program.cs`:

```csharp
using System.Diagnostics.Metrics;
using Community.Zabbix;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using OpenTelemetry;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<HostOptions>(host => host.ShutdownTimeout = TimeSpan.FromSeconds(30));

builder.AddZabbixClient();                                                  // ConnectionStrings:Zabbix
builder.AddZabbixWireClient();                                              // ConnectionStrings:ZabbixWire
builder.AddZabbixPushAgent("orders")                                        // ConnectionStrings:orders
    .AddMeter(OrderMetrics.MeterName)                                       // orders.placed
    .AddPoll(new ZabbixItemKey<long>("app.memory"), TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false))
    .UseHybridStore(builder.Configuration["BufferPath"] ?? "buffer");
builder.Services.AddSingleton<OrderMetrics>();
builder.Services.AddHostedService<ReleaseNote>();

builder.Services.AddHealthChecks().AddZabbixClient().AddZabbixPushAgent("orders");

builder.Logging.EnableRedaction();
builder.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(ZabbixTelemetryNames.Subscription))
    .WithMetrics(metrics => metrics.AddMeter(ZabbixTelemetryNames.Subscription))
    .WithLogging()
    .UseOtlpExporter();                                                     // OTEL_EXPORTER_OTLP_ENDPOINT

WebApplication app = builder.Build();
app.MapPost("/orders", (OrderMetrics metrics) => metrics.Placed.Add(1));
app.MapGet("/problems", async (ZabbixClient zabbix, CancellationToken cancellationToken) =>
{
    IReadOnlyList<ZabbixProblem> problems = await zabbix.Problems.ListAsync(q => q.Limit = 20, cancellationToken);
    return problems.Select(problem => problem.Name).ToArray();
});
app.MapHealthChecks("/live", new HealthCheckOptions { Predicate = _ => false });       // the process answers
app.MapHealthChecks("/health/zabbix");                                                 // so does Zabbix
await app.RunAsync();

internal sealed class OrderMetrics(IMeterFactory meters)
{
    public const string MeterName = "Orders";

    public Counter<long> Placed { get; } = meters.Create(MeterName).CreateCounter<long>("orders.placed", "{order}");
}

/// <summary>Records the version once, at each start.</summary>
internal sealed class ReleaseNote(ZabbixWireClient wire, ILogger<ReleaseNote> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            string version = typeof(ReleaseNote).Assembly.GetName().Version?.ToString() ?? "unknown";
            ZabbixSenderResponse reply = await wire.SendAsync("orders-01", new ZabbixItemKey<string>("app.release"), version, stoppingToken);
            if (reply.HasFailures) logger.LogWarning("Zabbix didn't take the release: check the item and its allowed hosts");
        }
        catch (Exception failed) when (failed is not OperationCanceledException)
        {
            logger.LogWarning("The release wasn't recorded: {ErrorType}", failed.GetType().Name);      // no reason to stop the service
        }
    }
}
```

`appsettings.json` holds the addresses and the retries. The `;` separates the nodes of one high-availability cluster:

```json
{
  "Logging": { "LogLevel": { "Default": "Information", "Polly": "Warning" } },
  "ConnectionStrings": {
    "Zabbix": "https://zabbix.example/",
    "ZabbixWire": "zbx-server-01;zbx-server-02",
    "orders": "zbx-server-01;zbx-server-02"
  },
  "Zabbix": {
    "Client": {
      "Resilience": {
        "AttemptTimeout": { "Timeout": "00:00:05" },
        "TotalRequestTimeout": { "Timeout": "00:00:20" }
      }
    },
    "WireClient": { "Resilience": { "Request": { "TotalTimeout": "00:00:20" } } },
    "PushAgents": {
      "orders": {
        "HostName": "orders-01",
        "Send": { "DrainTimeout": "00:00:10" },
        "Resilience": { "Upload": { "Retry": { "MaxDelay": "00:00:30" } } }
      }
    }
  }
}
```

- **The two clients give up, the agent doesn't.** Someone waits for a client's call, so it ends within 20 seconds. The agent retries
  a batch until the server takes it.
- **The token comes from the environment,** as `Zabbix__Client__ApiToken`.
  [Keep secrets and rotate them](secrets-and-rotation.md) reads it from a file instead.
- **A liveness probe must not ask Zabbix.** `/live` runs no check, so an outage of Zabbix doesn't restart your service. Point an
  alert at `/health/zabbix`, and no probe.
- **The wire client has no health check.** The agent's check covers the same server.

To try it against the lab, before any container:

```bash
export Zabbix__Client__ApiToken="$ZABBIX_API_TOKEN" ConnectionStrings__Zabbix="$ZABBIX_URL"
export ConnectionStrings__ZabbixWire="$ZABBIX_SERVER" ConnectionStrings__orders="$ZABBIX_SERVER"
dotnet run --urls http://localhost:8081
```

## Give it time to stop

Three times must fit in each other:

| Setting | Here | Why |
| --- | --- | --- |
| `Send.DrainTimeout` | 10 s | The agent uses it twice: to finish its sources, then to empty its store |
| `HostOptions.ShutdownTimeout` | 30 s | It covers both windows, and your own services |
| The container's stop timeout | 40 s | It must be the longest. Docker and podman kill after 10 seconds unless you say otherwise |

With a hybrid store, the agent stops draining at the first attempt that fails, and saves the rest to disk. The next process
sends it.

```dockerfile
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY publish/ .
RUN mkdir /var/lib/orders && chown $APP_UID /var/lib/orders
USER $APP_UID
ENTRYPOINT ["dotnet", "OrdersService.dll"]
```

```bash
dotnet publish -c Release -o publish
docker build -t orders-service .
docker run -d --name orders --stop-timeout 40 -p 8081:8080 -v orders-buffer:/var/lib/orders \
  -e BufferPath=/var/lib/orders -e Zabbix__Client__ApiToken="$ZABBIX_API_TOKEN" \
  -e OTEL_EXPORTER_OTLP_ENDPOINT=http://collector:4317 orders-service
```

The container must reach the addresses in `appsettings.json`, and the client sends its token over HTTPS only, except to your own
machine. The `aspnet:10.0` image runs a project that targets `net10.0`. Use the tag of your own target.

## See it work

```bash
curl -X POST http://localhost:8081/orders
curl http://localhost:8081/health/zabbix        # Healthy
```

These work with `dotnet run` and with the container. *Monitoring > Latest data* shows the release of `orders-01` at once, and
its memory and orders within a minute.

Then try an outage. Stop the Zabbix server for a few minutes and keep placing orders. `/live` still answers, and
`/health/zabbix` turns `Degraded`, then `Unhealthy` once nothing was delivered for five minutes. Stop the service, start the
server, and start the service again. The values from before the stop arrive with their own times.

## Before production

- **Alert on lost work.** These events mean values are gone or soon will be. [Log events](../reference/log-events.md) lists them all.

  | Event | What happened |
  | --- | --- |
  | 1002 | The server took the request and refused values in it: a missing item, or an address it doesn't allow |
  | 2000, 2004 | The store's disk failed, or it couldn't save what memory held |
  | 2100 | A full store dropped values |
  | 3002, 3003, 3005 | A source, a loop or a poll failed |
  | 3008 | Values were left behind at stop |

- **Watch the backlog** with `zabbix.store.pending` and `zabbix.store.dropped`. [Send a lot of values](high-throughput.md) says what to change.
- **Give each replica its own host and its own buffer.** A store's directory belongs to one process.
- **Encrypt both ways in**: HTTPS for the API, and [TLS or PSK](../sdk/14-tls-and-psk.md) for the wire client and the agent.
- **Put authorization on your endpoints.** `/problems` shows what the token may read, so give it
  [the least it needs](least-privilege-automation.md).

## Clean up

```bash
docker rm -f orders && docker volume rm orders-buffer
```

```csharp
await zabbix.Hosts.ByName("orders-01").DeleteAsync();
await zabbix.HostGroups.ByName("Orders service").DeleteAsync();
```

Next: [Keep secrets and rotate them](secrets-and-rotation.md).

Related: [Configuration](../sdk/13-configuration.md) · [Configuration keys](../reference/configuration-keys.md) ·
[Telemetry](../sdk/15-telemetry.md) · [Stores](../sdk/09-stores.md)
