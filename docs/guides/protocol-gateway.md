<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Poll devices Zabbix can't reach

One proxy of yours polls many devices over a protocol Zabbix doesn't speak. Each device is a normal host, with a template,
intervals and triggers that operators manage in the frontend.

## Why do it this way

The usual answer is an external check: a script that a Zabbix proxy starts once per item per interval. That works for a few devices.
With hundreds, each check pays for a new process and a new connection, a slow device holds a poller, and the script must be
deployed to every proxy.

A gateway proxy is one process that knows the protocol:

- Connections, rate limits and caches are shared between checks.
- What to collect, and how often, stays on the server. A new item on the template reaches the gateway within seconds.
- Values wait in the proxy's store while the server is unreachable.

If only one machine is involved, a [custom agent](../sdk/08-custom-items.md) is simpler.

## How it works

The proxy receives the items of every host assigned to it. It takes those of type **External check**, whose key it knows, runs
them when they're due, and writes each answer to `Store`. The type matters only as a marker. Zabbix's own proxy would run a script
for it, and yours runs your code.

Everything it needs is in `proxy.Configuration`: the items, and each host's interfaces, where the addresses are. The gateway needs
no API token.

## Before you start

This guide continues [Feed your own checks into network discovery](network-discovery.md): its server objects, its stand-in devices,
and its environment variables. Leave that guide's proxy stopped, because a proxy's name can run in one process at a time. To run
both jobs, put them in one program.

The hosts must be enabled, because the server sends a proxy no items of a disabled host. If you tried losing a device in that guide on
Zabbix 8.0.0, its host is still disabled when the device returns: enable it under *Data collection > Hosts* first.

Add an item and a trigger to the template. The discovered hosts get both:

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    Environment.GetEnvironmentVariable("ZABBIX_URL")!,
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixTemplateId templateId =
    (await zabbix.Templates.GetByNameAsync("Acme 7100")).TemplateId!.Value;
await zabbix.Items.CreateAsync(
    templateId.Value,
    new ZabbixItemKey<double>("acme.temp"),
    ZabbixItemType.External,
    item =>
    {
        item.Name = "Temperature";
        item.Units = "°C";
        item.Delay = TimeSpan.FromSeconds(30);
    });
await zabbix.Triggers.CreateAsync(
    "{HOST.NAME} is too hot",
    "last(/Acme 7100/acme.temp)>75",
    trigger => trigger.Severity = ZabbixSeverity.High);
```

A template's id is passed as its number, because the API takes a template wherever an item takes a host.

## Write the gateway

The device's protocol, as in the first guide:

```csharp
using System.Net;
using System.Net.Sockets;

static class AcmeDevice
{
    public const int Port = 7100;

    /// <summary>
    /// Sends one command and reads the answer; null when the device doesn't answer within two
    /// seconds.
    /// </summary>
    public static async Task<string?> AskAsync(
        IPAddress address,
        string command,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, Port, deadline.Token);
            await using var writer = new StreamWriter(client.GetStream());
            using var reader = new StreamReader(client.GetStream());
            await writer.WriteLineAsync(command.AsMemory(), deadline.Token);
            await writer.FlushAsync(deadline.Token);
            return await reader.ReadLineAsync(deadline.Token);
        }
        catch (Exception error) when (error is SocketException or IOException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }
}
```

The gateway:

```csharp
using System.Collections.Concurrent;
using System.Net;
using Community.Zabbix;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

ConcurrentQueue<ZabbixItemId> checkNow = new();
await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("site-gateway")
    .WithServer(Environment.GetEnvironmentVariable("ZABBIX_SERVER")!)
    .Configure(o => o.WaitForServerAtStart = true)
    .OnTask((task, cancellationToken) =>
    {
        if (task is { Type: ZabbixProxyTaskType.CheckNow, ItemId: { } itemId })
            checkNow.Enqueue(itemId);
        return ValueTask.FromResult<ZabbixProxyTaskResult?>(null); // check-now has no result
    })
    .Build();
await proxy.StartAsync(stop.Token);

Dictionary<ZabbixItemId, DateTimeOffset> due = [];
using var tick = new PeriodicTimer(TimeSpan.FromSeconds(1));
try
{
    while (await tick.WaitForNextTickAsync(stop.Token))
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        // one revision for the whole round
        ZabbixProxyConfiguration configuration = proxy.Configuration;
        while (checkNow.TryDequeue(out ZabbixItemId asked))
            due[asked] = now;

        var items = configuration.Items.Values
            .Where(item =>
                item.Type == ZabbixItemType.External
                && item.Key == "acme.temp"
                && item.Status == ZabbixItemStatus.Active
                && configuration.Hosts[item.HostId].Status == ZabbixHostStatus.Enabled
                && (!due.TryGetValue(item.ItemId, out DateTimeOffset next) || next <= now))
            .ToList();
        foreach (var item in items)
        {
            DateTimeOffset? nextCheck = item.Delay.GetNextCheck(
                now,
                TimeZoneInfo.Local,
                (long)item.ItemId.Value);
            due[item.ItemId] = nextCheck ?? DateTimeOffset.MaxValue;
        }

        await Parallel.ForEachAsync(
            items,
            new ParallelOptions { MaxDegreeOfParallelism = 32, CancellationToken = stop.Token },
            async (item, ct) =>
            {
                var device = configuration.Hosts[item.HostId];
                string host = device.HostName;
                string? answer = device.Interfaces is [var first, ..]
                    && IPAddress.TryParse(first.Address, out IPAddress? address)
                    ? await AcmeDevice.AskAsync(address, "TEMP", ct)
                    : null;
                await proxy.Store!.WriteAsync(
                    answer is not null
                        ? new ZabbixValue(host, item.Key, answer, DateTimeOffset.UtcNow)
                        : new ZabbixValue(
                            host,
                            item.Key,
                            "The device did not answer.",
                            DateTimeOffset.UtcNow)
                        {
                            IsSupported = false
                        },
                    ct);
                Console.WriteLine($"{DateTime.Now:T} {host} {item.Key} = {answer ?? "no answer"}");
            });
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
}
```

- **`GetNextCheck` spreads the load.** It applies the item's interval, flexible and scheduling intervals included, and shifts each
  item by its id, so a thousand items of 30 seconds don't fire together.
- **A device that doesn't answer makes the item not supported**, with the reason beside it in the frontend. Its triggers go to
  unknown instead of comparing an old value. Write `0` to an availability item instead if you want a trigger on silence.
- **Check now works.** The frontend's *Execute now* reaches `OnTask` as a check-now task, and the item is made due at once.
- **Checks are bounded.** At most 32 run together, and each has a deadline of two seconds.

## See it work

```text
06:20:49 reactor-02 acme.temp = 68.4
06:20:50 reactor-01 acme.temp = 66.6
06:21:15 reactor-01 acme.temp = 63.4
06:21:19 reactor-02 acme.temp = 68.0
```

The third line is *Execute now*, pressed on `reactor-01`. *Monitoring > Latest data* shows the temperatures, and a problem opens for a
device above 75 °C.

## Before production

- **Don't let one slow device delay the rest.** This loop waits for a round of checks to finish before it starts the next. The
  [CustomProxy sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/CustomProxy) has a scheduler that runs each
  check on its own, with tests.
- **Keep values across a restart** with a database store ([Keep values through an outage](../sdk/11-proxies.md#keep-values-through-an-outage)).
- **Read many values at once** when the protocol allows it. Ask a device once, and write a value for each of its items.
- **Resolve names and macros if you use them.** `Address` is the interface's IP address or its DNS name, as the host is set up, and
  it can hold a user macro, as an interval and a key's parameters can. `configuration.ResolveMacros(text, device)` and
  `configuration.ResolveKey(item)` give what the server would use. This gateway takes an IP address, and keys and intervals without
  macros.
- **Run a second gateway** as another proxy, and split the hosts between them.

## Clean up

Keep the objects if you go on to the next guide. Otherwise, stop the gateway and follow [the first guide's
clean-up](network-discovery.md#clean-up). It deletes the hosts and the template, and with the template the item and the trigger
this guide added.

Next: [Run remote commands through a proxy](remote-commands.md).
