<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Learn the .NET SDK

This path takes a C# developer from a first call to agents and proxies running in production applications. It has six levels, and
each builds on the ones before it. A level doesn't repeat the guides: it tells you what to read, in what order, what to try, and how
to tell you're ready for the next one.

> [!NOTE]
> Manage Zabbix from scripts rather than from C#? Follow [the PowerShell path](powershell.md) instead.

| Level | Stage | When you finish it, you can |
| --- | --- | --- |
| [1. Make your first calls](#level-1-make-your-first-calls) | Beginner | Create a host and an item, send a value, and read it back |
| [2. Manage Zabbix through the API](#level-2-manage-zabbix-through-the-api) | Beginner | Read, create, change, export, and import any API object, and handle what fails |
| [3. Send, read, and watch values](#level-3-send-read-and-watch-values) | Intermediate | Move monitoring data in and out of Zabbix, and watch it change |
| [4. Run an agent in your application](#level-4-run-an-agent-in-your-application) | Intermediate | Make your application a Zabbix agent that answers keys of your own |
| [5. Ship it to production](#level-5-ship-it-to-production) | Advanced | Host, configure, secure, observe, and test what you built |
| [6. Extend Zabbix](#level-6-extend-zabbix) | Advanced | Run proxies, listeners, and plugins of your own |

Each level has the same parts:

- **What you'll learn:** the skills the level adds.
- **Read:** the pages and sections to read, in order. The guides hold the code, and the build compiles every sample in them.
- **Try it:** the [samples](../../samples/README.md) to run, and exercises that change them. Each exercise has a hint that names the
  section with the answer.
- **Check yourself:** what you should be able to do before you move on.

## Before you start

- You write C# and know `async` and `await`.
- You have the .NET 10 or .NET 11 SDK.
- You have a Zabbix 7.0, 7.4, or 8.0 server you may change. To run one, see [Run a lab server](lab.md).
- Zabbix is new to you? Read [Zabbix concepts](concepts.md) first. It explains hosts, items, keys, and the two protocols that the
  rest of the path builds on.

There's no release yet: build the packages from source, as [Install](../INSTALL.md#from-source) shows, and reference them as
[Use your own build](../INSTALL.md#use-your-own-build) shows. In [a codespace](lab.md#use-a-codespace), the SDK and a lab server
are ready, and the [single-file samples](https://github.com/schroeder247/community-zabbix/tree/main/samples/SingleFile) run with `dotnet run` and no project.

## Level 1: Make your first calls

**Stage:** Beginner. **Before it:** [Before you start](#before-you-start).

### What you'll learn

- Connect to the API with `ZabbixClient` and an API token.
- Create a host group, a host, and a trapper item, and read them back.
- Send a value with `ZabbixWireClient`, and read it from the item's history.
- Tell one API error from another.

### Read

1. [Get started with the SDK](../GETTING-STARTED.md): every section, from *Create the project* to *Run it*.
2. The README's [Key concepts](../../README.md#key-concepts) and [Four ways in](../../README.md#four-ways-in): the two clients, the
   agents, and the four ways every component is created.

### Try it

Run the [GettingStarted](https://github.com/schroeder247/community-zabbix/tree/main/samples/GettingStarted),
[QueryApi](https://github.com/schroeder247/community-zabbix/tree/main/samples/QueryApi),
[SendValues](https://github.com/schroeder247/community-zabbix/tree/main/samples/SendValues), and
[ReadAgentItem](https://github.com/schroeder247/community-zabbix/tree/main/samples/ReadAgentItem) samples against your lab server.
For a first program with no project at all, run `dotnet run samples/SingleFile/ListHosts.cs`.

**Exercise 1.1: List only the disabled hosts.** Change QueryApi, or the single-file `ListHosts.cs`, so it lists the hosts that are
disabled, and nothing else.

<details>
<summary>Hint</summary>

`Filter` matches a field exactly, and `Search` matches part of one. See [Read it back](../GETTING-STARTED.md#read-it-back) and
[Read objects](../guides/api-client.md#read-objects).

</details>

<details>
<summary>Solution</summary>

```csharp
await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

var disabled = await zabbix.Hosts.GetAsync(q =>
{
    q.Filter.Status = [ZabbixHostStatus.Disabled];
    q.Output = [ZabbixHostFields.HostName, ZabbixHostFields.VisibleName];
});
foreach (ZabbixHost host in disabled)
    Console.WriteLine($"{host.HostName} ({host.VisibleName})");
```

`Filter` matches exactly, so `Status = [Disabled]` returns disabled hosts and nothing else. Naming the fields in `Output`
keeps the reply small.

</details>

**Exercise 1.2: Send a number with a fraction.** Create a trapper item that keeps floats, and send it `0.5`.

<details>
<summary>Hint</summary>

The type you give `ZabbixItemKey<T>` decides the item's value type, and what a send of that key accepts. See
[Create a host and an item](../GETTING-STARTED.md#create-a-host-and-an-item).

</details>

<details>
<summary>Solution</summary>

```csharp
using System.Net;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixItemKey<double> ratio = new("app.ratio");                     // double: a float item
ZabbixHost host = await zabbix.Hosts["gs-web-01"].GetAsync();
await zabbix.Items.CreateAsync(host.HostId!.Value, ratio, ZabbixItemType.Trapper, item =>
    item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0")]);            // a lab only: anyone may send

await using var wire = new ZabbixWireClient("zabbix.example:10051");
ZabbixSenderResponse sent = await wire.SendAsync("gs-web-01", ratio, 0.5);
Console.WriteLine($"processed={sent.Processed} failed={sent.Failed}");
```

`ZabbixItemKey<double>` makes the item a float item, and a send of the key takes a `double`. If `failed=1`, the server
doesn't know the new item yet: send again after its next configuration refresh, as
[Send a value](../GETTING-STARTED.md#send-a-value) does.

</details>

### Check yourself

- You can say when to use `ZabbixClient` and when to use `ZabbixWireClient`.
- Your token stays out of your source.
- You know why the first value sent to a new item can fail, and what to do about it.
- You branch on an error's `Kind`, not on its message.

## Level 2: Manage Zabbix through the API

**Stage:** Beginner. **Before it:** level 1.

### What you'll learn

- Create a client with its builder, and authenticate with a token or a user name and password.
- Choose what a read returns, and read a long list page by page.
- Create and update objects with lambdas, and send several calls in one request.
- Handle errors, set retries and timeouts, and check what the server's version supports.
- Export, copy, and import configuration, and link to an object's page in the frontend.

### Read

1. [The API client](../guides/api-client.md), in order: [Create a client](../guides/api-client.md#create-a-client),
   [Authenticate](../guides/api-client.md#authenticate), [Read objects](../guides/api-client.md#read-objects),
   [Create and update objects](../guides/api-client.md#create-and-update-objects),
   [Handle errors](../guides/api-client.md#handle-errors),
   [Change retries and timeouts](../guides/api-client.md#change-retries-and-timeouts),
   [Check what the server's version supports](../guides/api-client.md#check-what-the-servers-version-supports),
   [Send several calls in one request](../guides/api-client.md#send-several-calls-in-one-request),
   [Export, copy and import configuration](../guides/api-client.md#export-copy-and-import-configuration), and
   [Link to a page in the web frontend](../guides/api-client.md#link-to-a-page-in-the-web-frontend).
2. [Troubleshooting: The API](../TROUBLESHOOTING.md#the-api).

### Try it

**Exercise 2.1: Disable the lab's hosts.** Write a program that disables every host tagged `env` = `lab`, and turns them back on.

<details>
<summary>Hint</summary>

Read the hosts with their tags, then update each one through the client's indexer. See
[Read objects](../guides/api-client.md#read-objects) and [Create and update objects](../guides/api-client.md#create-and-update-objects).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix.Requests;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

var lab = await zabbix.Hosts.GetAsync(q =>
{
    q.Tags = [new ZabbixTagFilter("env") { Operator = ZabbixTagOperator.Equal, Value = "lab" }];
    q.Output = [ZabbixHostFields.HostId, ZabbixHostFields.HostName];
});

foreach (ZabbixHost host in lab)
    await zabbix.Hosts[host.HostId!.Value].UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);
Console.WriteLine($"disabled {lab.Count}");

foreach (ZabbixHost host in lab)
    await zabbix.Hosts[host.HostId!.Value].UpdateAsync(h => h.Status = ZabbixHostStatus.Enabled);
Console.WriteLine($"enabled {lab.Count}");
```

A node by id, `Hosts[id]`, sends the update without reading the host first. The lambda sets only `Status`, so nothing else
changes.

</details>

**Exercise 2.2: Copy a host.** Export a host, and import it under another name.

<details>
<summary>Hint</summary>

See [Export, copy and import configuration](../guides/api-client.md#export-copy-and-import-configuration).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix.Requests;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixHost source = await zabbix.Hosts["web-01"].GetAsync();
ZabbixConfigurationDocument export = await zabbix.Configuration.ExportDocumentAsync(
    new ZabbixConfigurationExportOptionRequest { Hosts = [source.HostId!.Value] });

await zabbix.Configuration.ImportDocumentAsync(export.RenameHost("web-01", "web-01-copy"));
ZabbixHost copy = await zabbix.Hosts["web-01-copy"].GetAsync();
Console.WriteLine($"copied to {copy.HostName} ({copy.HostId})");
```

`RenameHost` renames the host and its references inside the document, so the import creates a new host. The node's
`CopyAsync("web-01-copy")` does the same three steps in one call.

</details>

**Exercise 2.3: Create three groups in one request.** Then make one of the three fail, and read which one did.

<details>
<summary>Hint</summary>

Each call in a batch reads its own result or error. See
[Send several calls in one request](../guides/api-client.md#send-several-calls-in-one-request).

</details>

<details>
<summary>Solution</summary>

```csharp
await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

await using ZabbixBatch batch = zabbix.CreateBatch();
batch.Add(z => z.HostGroups.CreateAsync("Batch A"));
batch.Add(z => z.HostGroups.CreateAsync("Batch B"));
batch.Add(z => z.HostGroups.CreateAsync("Zabbix servers"));        // exists on every server, so this one fails
await batch.SendAsync();

foreach (ZabbixBatchCall call in batch.Calls)
    Console.WriteLine(call.Exception is { } failure ? $"failed: {failure.Message}" : "created");
```

The three creates go in one request. Each call has its own outcome, and the failed one doesn't undo the others: a batch
saves round trips, but it isn't a transaction.

</details>

### Check yourself

- You can say which failures the client retries, and why it never retries a write the server may have received
  ([What gets retried](../guides/api-client.md#what-gets-retried)).
- You ask for only the fields you use.
- You know what `ZabbixVersionException` means, and when it's thrown.

## Level 3: Send, read, and watch values

**Stage:** Intermediate. **Before it:** level 2.

### What you'll learn

- Send values, read the reply, and keep values through an outage.
- Reach an HA cluster, and retry a call.
- Read an item from an agent, and ask a server for its status and queue.
- Read latest values and history as typed values, and backfill values with their own clocks.
- Watch values as they arrive, and stop the watch.

### Read

1. [The wire client](../guides/wire-client.md): [Send a value](../guides/wire-client.md#send-a-value),
   [HA nodes and redirects](../guides/wire-client.md#ha-nodes-and-redirects), [Retry a call](../guides/wire-client.md#retry-a-call),
   [Read an item from an agent](../guides/wire-client.md#read-an-item-from-an-agent), and
   [Ask a server for its status and queue](../guides/wire-client.md#ask-a-server-for-its-status-and-queue).
2. [The tree and the watcher](../guides/tree-and-watcher.md): [Choose what to read](../guides/tree-and-watcher.md#choose-what-to-read),
   [Read the latest values](../guides/tree-and-watcher.md#read-the-latest-values), [Read history](../guides/tree-and-watcher.md#read-history),
   [Read a typed item](../guides/tree-and-watcher.md#read-a-typed-item), [Watch values](../guides/tree-and-watcher.md#watch-values), and
   [Cancel a read and stop a watch](../guides/tree-and-watcher.md#cancel-a-read-and-stop-a-watch).
3. [Store values with their own clocks](../guides/api-client.md#store-values-with-their-own-clocks).
4. Troubleshooting: [Sending values](../TROUBLESHOOTING.md#sending-values),
   [Reading an item from an agent](../TROUBLESHOOTING.md#reading-an-item-from-an-agent), and
   [Asking a server for its status](../TROUBLESHOOTING.md#asking-a-server-for-its-status).

### Try it

Run the [WatchValues](https://github.com/schroeder247/community-zabbix/tree/main/samples/WatchValues) and
[AskServer](https://github.com/schroeder247/community-zabbix/tree/main/samples/AskServer) samples. The single-file
`WatchGroup.cs` and `SendValue.cs` do the exercise below with no project.

**Exercise 3.1: Watch what you send.** Run WatchValues on your lab's group in one terminal, and send a value every ten seconds
from another. Each value should appear once.

<details>
<summary>Hint</summary>

See [Send a value](../guides/wire-client.md#send-a-value) and [Watch values](../guides/tree-and-watcher.md#watch-values).

</details>

<details>
<summary>Solution</summary>

Run each in its own terminal, from the repository root:

```bash
dotnet run --project samples/WatchValues -- "Getting started"
```

```bash
export ZABBIX_SERVER=zabbix.example
while true; do dotnet run --project samples/SendValues; sleep 10; done
```

The watcher reads the history written since the newest clock it has seen, so each value shows once, even when two sends
land in the same poll.

</details>

**Exercise 3.2: Backfill an hour.** Write sixty values to a trapper item, one for each minute of the last hour, and read them back
as history.

<details>
<summary>Hint</summary>

The API's `history.push` stores values with the clocks you give them. See
[Store values with their own clocks](../guides/api-client.md#store-values-with-their-own-clocks).

</details>

<details>
<summary>Solution</summary>

```csharp
await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixItemKey<ulong> requests = new("app.requests");
DateTimeOffset now = DateTimeOffset.UtcNow;
List<ZabbixValue> values = [.. Enumerable.Range(1, 60).Select(minute =>
    new ZabbixValue("gs-web-01", "app.requests", 100 + minute, now.AddMinutes(minute - 61)))];

ZabbixHistoryPushResult result = await zabbix.History.PushAsync(values);
int refused = (result.Values ?? []).Count(row => row.Error is not null);
Console.WriteLine($"stored {values.Count - refused}, refused {refused}");

await foreach (ZabbixSample<ulong> sample in zabbix.Hosts["gs-web-01"].GetHistoryAsync(requests, TimeSpan.FromHours(1)))
    Console.WriteLine($"{sample.Clock:u} {sample.Value}");
```

`history.push` stores each value at the clock you give it, which a send over the Zabbix protocol can't. A refused value
doesn't throw: its row in `Values` holds the error, and the others are stored.

</details>

### Check yourself

- You can tell, from a send's reply, how many values the server took and how many it refused.
- You know which requests a wire client retries, and which it never sends twice.
- You know what a watch does when a read fails, and how to stop one.

## Level 4: Run an agent in your application

**Stage:** Intermediate. **Before it:** level 3.

An agent answers keys. What the server asks for is configuration: the items on a host, and the templates that bring them. You
manage that through the API, as in level 2, or in the frontend, apart from the agent.

### What you'll learn

- Send values on a schedule with a push agent, including your application's `System.Diagnostics.Metrics`.
- Answer the server's active checks and its polls, with keys of your own.
- Answer typed and discovery items, with handlers and providers, and test a key without a server.
- Use and restrict Zabbix's own keys, which every agent answers.
- Keep values until the server has them, across restarts.
- Load keys from a plugin folder, and read the host's other .NET applications.

### Read

1. [Agents](../guides/zabbix-agents.md): [Send values on a schedule](../guides/zabbix-agents.md#send-values-on-a-schedule),
   [Answer the server's active checks](../guides/zabbix-agents.md#answer-the-servers-active-checks),
   [Answer the server's polls](../guides/zabbix-agents.md#answer-the-servers-polls),
   [Answer your own item keys](../guides/zabbix-agents.md#answer-your-own-item-keys),
   [Start and stop an agent](../guides/zabbix-agents.md#start-and-stop-an-agent), and
   [Read an agent's status](../guides/zabbix-agents.md#read-an-agents-status).
2. [Items](../guides/items.md), from [Answer a typed item](../guides/items.md#answer-a-typed-item) to
   [The rules every key follows](../guides/items.md#the-rules-every-key-follows).
3. [Bundled items](../guides/bundled-items.md): [Read them with their types](../guides/bundled-items.md#read-them-with-their-types) and
   [On, off, and restricted](../guides/bundled-items.md#on-off-and-restricted).
4. [Stores](../guides/stores.md): [Keep an agent's values across restarts](../guides/stores.md#keep-an-agents-values-across-restarts)
   and [Use the EF Core store](../guides/stores.md#use-the-ef-core-store).
5. [Plugins](../guides/plugins.md): [Write a plugin](../guides/plugins.md#write-a-plugin),
   [Publish a plugin to the folder](../guides/plugins.md#publish-a-plugin-to-the-folder), and
   [Choose what loads](../guides/plugins.md#choose-what-loads).
6. Optional: [.NET applications](../guides/dotnet-applications.md): [Run the agent](../guides/dotnet-applications.md#run-the-agent) and
   [The keys](../guides/dotnet-applications.md#the-keys), the keys an agent answers about the host's other .NET applications.

### Try it

The single-file `ActiveAgent.cs` answers a key in the server's active checks: create the item that asks for it on the server
first, as its [README](https://github.com/schroeder247/community-zabbix/tree/main/samples/SingleFile) says. Then run the [PushAgent](https://github.com/schroeder247/community-zabbix/tree/main/samples/PushAgent),
[ActiveAgent](https://github.com/schroeder247/community-zabbix/tree/main/samples/ActiveAgent),
[PassiveAgent](https://github.com/schroeder247/community-zabbix/tree/main/samples/PassiveAgent),
[AppMetrics](https://github.com/schroeder247/community-zabbix/tree/main/samples/AppMetrics), and
[ItemPlugin](https://github.com/schroeder247/community-zabbix/tree/main/samples/ItemPlugin) samples.

**Exercise 4.1: Send your application's metrics.** Count something in a program with a `Meter`, and have a push agent send it.

<details>
<summary>Hint</summary>

See [Run an agent](../GETTING-STARTED.md#run-an-agent) and
[Send or answer your application's metrics](../guides/zabbix-agents.md#send-or-answer-your-applications-metrics).

</details>

**Exercise 4.2: Discover your drives.** Answer a discovery item with one row per drive, and an item prototype's key with each drive's
free space.

<details>
<summary>Hint</summary>

See [Answer a discovery item](../guides/items.md#answer-a-discovery-item) and [Answer a typed item](../guides/items.md#answer-a-typed-item).

</details>

**Exercise 4.3: Test before you deploy.** Answer each of your keys without a server, and see what a key with the wrong parameters
answers.

<details>
<summary>Hint</summary>

See [Try a key without a server](../guides/items.md#try-a-key-without-a-server).

</details>

### Check yourself

- You can choose between a push, an active, and a passive agent for a given network.
- You can say which part is configuration, the items and templates on the server, and which is the agent's: answering keys.
- You know what an agent does with a value while the server is down.
- You can restrict which of Zabbix's own keys an agent answers.

## Level 5: Ship it to production

**Stage:** Advanced. **Before it:** level 4.

### What you'll learn

- Register clients and agents in a host, and bind them from `appsettings.json`, with secrets kept out of the file.
- Report health, and read an agent's configuration from Zabbix's own configuration file.
- Encrypt every connection with a pre-shared key or certificates, and renew them.
- Collect logs, traces, and metrics, and redact secrets from logs.
- Test the code that uses the SDK without a server.

### Read

1. [Configuration](../guides/configuration.md), every section.
2. Each piece in a host: [the API client](../guides/api-client.md#in-an-application-with-a-host) and
   [its health](../guides/api-client.md#report-the-clients-health), [the wire client](../guides/wire-client.md#register-it-in-a-host),
   and [the agents](../guides/zabbix-agents.md#in-an-application-with-a-host).
3. [TLS and PSK](../guides/tls-and-psk.md): [Connect with a pre-shared key](../guides/tls-and-psk.md#connect-with-a-pre-shared-key),
   [Connect with certificates](../guides/tls-and-psk.md#connect-with-certificates),
   [Secure an agent or proxy](../guides/tls-and-psk.md#secure-an-agent-or-proxy),
   [Renew a certificate or key](../guides/tls-and-psk.md#renew-a-certificate-or-key), and
   [Handle failures](../guides/tls-and-psk.md#handle-failures).
4. [Telemetry](../guides/telemetry.md): [Collect traces and metrics](../guides/telemetry.md#collect-traces-and-metrics),
   [Collect logs](../guides/telemetry.md#collect-logs), [Redact logs](../guides/telemetry.md#redact-logs),
   [See a retry](../guides/telemetry.md#see-a-retry), and [Run a local collector](../guides/telemetry.md#run-a-local-collector).
5. [Test code that uses the SDK](../guides/testing.md): [Replace a client](../guides/testing.md#replace-a-client),
   [Fake the server](../guides/testing.md#fake-the-server), and
   [Control time and read telemetry](../guides/testing.md#control-time-and-read-telemetry).
6. [Troubleshooting](../TROUBLESHOOTING.md#turn-on-logging) and [Known limitations](../KNOWN-LIMITATIONS.md).

### Try it

Run the [WorkerService](https://github.com/schroeder247/community-zabbix/tree/main/samples/WorkerService),
[PushWorker](https://github.com/schroeder247/community-zabbix/tree/main/samples/PushWorker),
[MinimalApi](https://github.com/schroeder247/community-zabbix/tree/main/samples/MinimalApi), and
[ClientTests](https://github.com/schroeder247/community-zabbix/tree/main/samples/ClientTests) samples.

**Exercise 5.1: Host your agent.** Move the agent from level 4 into a worker service. Bind its server from `appsettings.json`, keep the
token in user secrets, and add its health check.

<details>
<summary>Hint</summary>

See [Register from the host builder](../guides/configuration.md#register-from-the-host-builder),
[Keep secrets out of the document](../guides/configuration.md#keep-secrets-out-of-the-document), and
[Add a health check](../guides/zabbix-agents.md#add-a-health-check).

</details>

**Exercise 5.2: Test without a server.** Write a test of code that reads a host, and make it pass with no Zabbix server. Then make the
fake answer with an error, and test that your code handles it.

<details>
<summary>Hint</summary>

See [Answer the API client from a fake API](../guides/testing.md#answer-the-api-client-from-a-fake-api) and
[Throw what the client throws](../guides/testing.md#throw-what-the-client-throws).

</details>

**Exercise 5.3: Encrypt the sender.** Give your lab host a pre-shared key, and send it a value over TLS.

<details>
<summary>Hint</summary>

See [Connect with a pre-shared key](../guides/tls-and-psk.md#connect-with-a-pre-shared-key).

</details>

<details>
<summary>Solution</summary>

```csharp
using System.Security.Cryptography;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

byte[] key = RandomNumberGenerator.GetBytes(32);
await zabbix.Hosts["gs-web-01"].UpdateAsync(h =>
{
    h.TlsAccept = ZabbixTlsAcceptModes.Psk;
    h.TlsPskIdentity = "gs-web-01";
    h.TlsPsk = Convert.ToHexString(key);
});

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    .WithServer("zabbix.example")
    .WithPsk("gs-web-01", key)
    .Build();
ZabbixItemKey<ulong> requests = new("app.requests");
ZabbixSenderResponse sent = await wire.SendAsync("gs-web-01", requests, 42UL);
Console.WriteLine($"processed={sent.Processed}");
```

The host now accepts only PSK connections, so a send without the key fails. Keep the key in a secret store, not in a file
next to the program.

</details>

### Check yourself

- No secret is in your source, your configuration files, or your logs.
- Your application reports when it can't reach Zabbix, and you can see each retry.
- Your tests run without a network.

## Level 6: Extend Zabbix

**Stage:** Advanced. **Before it:** level 5.

### What you'll learn

- Run active and passive proxies, report to an HA cluster, and keep values through an outage.
- Handle the server's tasks, and add data of your own to a proxy's uploads.
- Relay values from senders, receive a connector's stream, and build a listener from its pieces.
- Answer keys that only one platform has.
- Build for trimming and native AOT.

### Read

1. [Proxies](../guides/proxies.md): [Run an active proxy](../guides/proxies.md#run-an-active-proxy),
   [Run a passive proxy](../guides/proxies.md#run-a-passive-proxy), [Send values to a proxy](../guides/proxies.md#send-values-to-a-proxy),
   [Keep values through an outage](../guides/proxies.md#keep-values-through-an-outage),
   [Handle tasks and add your own data](../guides/proxies.md#handle-tasks-and-add-your-own-data), and
   [Encrypt a proxy's connections](../guides/proxies.md#encrypt-a-proxys-connections).
2. [Listeners](../guides/listeners.md): [Relay values from senders](../guides/listeners.md#relay-values-from-senders),
   [Choose who may connect](../guides/listeners.md#choose-who-may-connect),
   [Receive a connector's stream](../guides/listeners.md#receive-a-connectors-stream), and
   [Build your own from the pieces](../guides/listeners.md#build-your-own-from-the-pieces).
3. [Keys for one platform](../guides/items.md#keys-for-one-platform) and the [samples for one system](../../samples/README.md#samples-for-one-system).
4. [The link beneath the client](../guides/wire-client.md#the-link-beneath-the-client).
5. [Trimming and native AOT](../FEATURES.md#trimming-and-native-aot).

### Try it

Run the [CustomProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/CustomProxy),
[ProxyHost](https://github.com/schroeder247/community-zabbix/tree/main/samples/ProxyHost),
[PassiveProxyHost](https://github.com/schroeder247/community-zabbix/tree/main/samples/PassiveProxyHost), and
[RelayHost](https://github.com/schroeder247/community-zabbix/tree/main/samples/RelayHost) samples. On Windows, also run
[PerfCounters](https://github.com/schroeder247/community-zabbix/tree/main/samples/PerfCounters),
[WindowsServices](https://github.com/schroeder247/community-zabbix/tree/main/samples/WindowsServices), and
[WmiQueries](https://github.com/schroeder247/community-zabbix/tree/main/samples/WmiQueries).

**Exercise 6.1: Check something no agent can.** Add a check of your own to CustomProxy, such as a TLS certificate's days to expiry, and
see its values arrive on the server.

<details>
<summary>Hint</summary>

See [Run an active proxy](../guides/proxies.md#run-an-active-proxy) and
[Handle tasks and add your own data](../guides/proxies.md#handle-tasks-and-add-your-own-data).

</details>

**Exercise 6.2: Relay a site's senders.** Run RelayHost, point `zabbix_sender` at it, stop the server, and watch the values arrive when
it comes back.

<details>
<summary>Hint</summary>

See [Relay values from senders](../guides/listeners.md#relay-values-from-senders) and
[Keep values through an outage](../guides/wire-client.md#keep-values-through-an-outage).

</details>

### Check yourself

- You can choose between a relay, an active proxy, and a passive proxy for a remote site.
- You can say which keys a relay can't take, and why.
- You know what your proxy does with its values while the server is down.

## Go further

- [The .NET API reference](https://schroeder247.github.io/community-zabbix/api/): every public type and member.
- [Architecture](../design/architecture.md), [Design decisions](../design/decisions.md), and the
  [decision records](../adr/README.md): how the SDK is built, and why.
- [Generator diagnostics](../generator-diagnostics.md): what the source generator reports.
- [Contributing](../../CONTRIBUTING.md) and [Testing](../TESTING.md): build the repository, run its suites, and send a change.
- [The PowerShell path](powershell.md): the same server from a shell, for scripts and administration.
