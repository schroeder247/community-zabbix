<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Feed your own checks into network discovery

Zabbix's network discovery scans addresses with a fixed list of checks: ICMP, TCP ports, SNMP, Zabbix agents and a few more. This
guide replaces the scan with a check of your own and keeps everything after it. Discovery events, actions, templates, and
disabling lost hosts all stay Zabbix's.

## Why do it this way

Suppose a site has controllers that answer a vendor protocol on port 7100. A TCP check finds an open port and can't say what
answered. You could find the controllers yourself and call `host.create`, but then you also own duplicates, renames, templates,
groups, and what happens when a device disappears.

A proxy that reports discovery results leaves those to Zabbix:

- Operators change the address range, the interval and the actions in the frontend, without a release of your program.
- *Monitoring > Discovery* shows your devices beside everything else.
- The proxy needs no right to create hosts, and no API token at all. The server sends it the discovery rule.

Call the API directly instead when a system of record, such as a CMDB, must decide exactly which hosts exist.
[Keep hosts in step with Active Directory](active-directory-hosts.md) does that.

## How it works

```mermaid
sequenceDiagram
    participant D as Devices
    participant P as Your proxy
    participant S as Zabbix server
    S->>P: configuration, with the discovery rule
    loop every interval of the rule
        P->>D: your check
        D-->>P: name and model
        P->>S: discovery data: rule, check, address, value, up or down
        S->>S: discovery event, then actions
    end
    S->>S: host added, template linked
```

A discovery rule that belongs to a proxy is never run by the server. The server waits for the proxy's results, and each result
names the rule and the check it answers. It doesn't verify how the check was made. So the rule's checks become named slots, and
your code fills them.

Use the type **Zabbix agent** for a slot. It takes a key you choose, such as `acme.name`, and its value can name the host. The type
also decides the interface the new host gets: an agent slot gives an agent interface, and an SNMP slot an SNMP interface with the
slot's community.

## Before you start

You need a Zabbix server you may change, such as the [lab server](../start/lab.md), with `ZABBIX_URL`, `ZABBIX_API_TOKEN` and
`ZABBIX_SERVER` set as [the lab page shows](../start/lab.md#point-the-samples-and-scripts-at-it).

```bash
dotnet add package Community.Zabbix.Sdk --prerelease
dotnet add package Community.Zabbix.Proxy --prerelease
```

No controller at hand? This program stands in for two of them. Run it as a project of its own, on the machine that will run the
proxy. macOS answers only on `127.0.0.1` until you add the other addresses with `sudo ifconfig lo0 alias 127.0.0.11`.

```csharp
using System.Net;
using System.Net.Sockets;

await Task.WhenAll(Device("127.0.0.11", "reactor-01"), Device("127.0.0.12", "reactor-02"));

static async Task Device(string address, string name)
{
    using var listener = new TcpListener(IPAddress.Parse(address), 7100);
    listener.Start();
    while (true)
    {
        using TcpClient client = await listener.AcceptTcpClientAsync();
        using var reader = new StreamReader(client.GetStream());
        await using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true };
        await writer.WriteLineAsync(await reader.ReadLineAsync() switch
        {
            "ID" => $"{name};acme-7100",
            "TEMP" => (60 + Random.Shared.NextDouble() * 20)
                .ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
            "RESTART" => "OK",
            _ => "ERR",
        });
    }
}
```

## Set up the server

Run this once. It creates the proxy, the rule with its two slots, and two actions.

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    Environment.GetEnvironmentVariable("ZABBIX_URL")!,
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixProxyId proxyId = await zabbix.Proxies.CreateAsync(
    "site-gateway",
    ZabbixProxyOperatingMode.Active);
ZabbixHostGroupId groupId = await zabbix.HostGroups.CreateAsync("Site 01 devices");
ZabbixTemplateGroupId templateGroupId =
    await zabbix.TemplateGroups.CreateAsync("Site 01 templates");
ZabbixTemplateId templateId = await zabbix.Templates.CreateAsync("Acme 7100", [templateGroupId]);

ZabbixNetworkDiscoveryRuleId ruleId = await zabbix.NetworkDiscoveryRules.CreateAsync(
    "Acme devices",
    "127.0.0.11-13",
    [
        new(ZabbixNetworkDiscoveryCheckType.ZabbixAgent)
        {
            Key = "acme.name",
            Ports = "7100",
            // the host is named by what this check returns
            HostSource = ZabbixDiscoveredNameSource.Value,
        },
        new(ZabbixNetworkDiscoveryCheckType.ZabbixAgent) { Key = "acme.model", Ports = "7100" },
    ],
    rule =>
    {
        rule.ProxyId = proxyId;
        rule.Delay = TimeSpan.FromSeconds(30);
    });

ZabbixNetworkDiscoveryCheck model = await zabbix.NetworkDiscoveryChecks
    .Where(check => check.NetworkDiscoveryRuleId == ruleId && check.Key == "acme.model")
    .SingleAsync();
ZabbixNetworkDiscoveryCheckId modelCheck = model.NetworkDiscoveryCheckId!.Value;

await zabbix.Actions.CreateAsync("Add Acme devices", ZabbixEventSource.Discovery, action =>
{
    action.Filter = new(ZabbixConditionEvaluationType.And)
    {
        Conditions =
        [
            new(ZabbixActionConditionType.NetworkDiscoveryCheck) { Value = $"{modelCheck}" },
            new(ZabbixActionConditionType.DiscoveryValue)
            {
                Operator = ZabbixConditionOperator.Like,
                Value = "acme-7100"
            },
            new(ZabbixActionConditionType.DiscoveryStatus) { Value = "0" }, // 0 is up
        ],
    };
    action.Operations =
    [
        new(ZabbixOperationType.HostAdd),
        new(ZabbixOperationType.HostEnable),
        new(ZabbixOperationType.GroupAdd) { OperationGroup = [groupId] },
        new(ZabbixOperationType.TemplateAdd) { OperationTemplate = [templateId] },
        new(ZabbixOperationType.HostTagsAdd) { OperationTag = [("found-by", "site-gateway")] },
    ];
});
await zabbix.Actions.CreateAsync("Disable lost Acme devices", ZabbixEventSource.Discovery, action =>
{
    action.Filter = new(ZabbixConditionEvaluationType.And)
    {
        Conditions =
        [
            new(ZabbixActionConditionType.NetworkDiscoveryCheck) { Value = $"{modelCheck}" },
            new(ZabbixActionConditionType.DiscoveryStatus) { Value = "1" }, // 1 is down
            new(ZabbixActionConditionType.DiscoveryUptime)
            {
                Operator = ZabbixConditionOperator.MoreEqual,
                Value = "60"
            },
        ],
    };
    action.Operations = [new(ZabbixOperationType.HostDisable)];
});
Console.WriteLine($"rule {ruleId}");
```

- The actions filter on the check, not only on the rule, so each device triggers them once per scan.
- `HostEnable` brings a device back after the second action disabled it. Zabbix 8.0.0 doesn't do this: it runs the operation against
  the wrong host id, so a returned device stays disabled until someone enables it. Check your 8.0 release before you rely on it, or
  leave out the second action.
- The wait of 60 seconds keeps one missed answer from disabling a host. Use hours in production.

## Write the proxy

The check itself is ordinary .NET code. Put it in its own file:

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

The proxy reads the rule, runs the check on each address, and writes what it found:

```csharp
using System.Net;
using Community.Zabbix;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("site-gateway")
    .WithServer(Environment.GetEnvironmentVariable("ZABBIX_SERVER")!)
    .Configure(o => o.WaitForServerAtStart = true)
    .Build();
await proxy.StartAsync(stop.Token);

try
{
    while (true)
    {
        // The rule as an operator set it in the frontend. The server sends each change; a disabled
        // rule isn't there.
        var rule = proxy.Configuration.NetworkDiscoveryRules.Values
            .FirstOrDefault(rule => rule.Name == "Acme devices");
        if (rule is null)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), stop.Token);
            continue;
        }

        ZabbixNetworkDiscoveryCheckId nameCheck = rule.Checks
            .Single(check => check.Key == "acme.name").NetworkDiscoveryCheckId;
        ZabbixNetworkDiscoveryCheckId modelCheck = rule.Checks
            .Single(check => check.Key == "acme.model").NetworkDiscoveryCheckId;
        await Parallel.ForEachAsync(
            Addresses(rule.IPRange),
            new ParallelOptions { MaxDegreeOfParallelism = 32, CancellationToken = stop.Token },
            async (address, ct) =>
            {
                // "reactor-01;acme-7100"
                string[]? identity = (await AcmeDevice.AskAsync(address, "ID", ct))?.Split(';');
                bool isUp = identity is [_, _];
                await proxy.DiscoveryStore!.WriteAsync(
                    new ZabbixProxyDiscoveredHost(
                        rule.NetworkDiscoveryRuleId,
                        address,
                        DateTimeOffset.UtcNow,
                        [
                            new(nameCheck, AcmeDevice.Port, isUp, identity?[0]),
                            new(modelCheck, AcmeDevice.Port, isUp, identity?[^1]),
                        ]),
                    ct);
                Console.WriteLine(
                    $"{address}: {(isUp ? string.Join(' ', identity!) : "no answer")}");
            });
        // null when the delay is a macro
        await Task.Delay(rule.Delay.Length ?? TimeSpan.FromMinutes(1), stop.Token);
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
}

// 192.0.2.10, 192.0.2.10-20, and several of them with commas.
static IEnumerable<IPAddress> Addresses(string ranges)
    => ranges.Split(',', StringSplitOptions.TrimEntries).SelectMany(range =>
    {
        string[] ends = range.Split('-');
        byte[] first = IPAddress.Parse(ends[0]).GetAddressBytes();
        int last = ends.Length == 2 ? int.Parse(ends[1]) : first[^1];
        return Enumerable.Range(first[^1], last - first[^1] + 1)
            .Select(octet => new IPAddress([.. first[..^1], (byte)octet]));
    });
```

- **The proxy needs no API token.** The server sends an active proxy its discovery rules with the rest of its configuration, and
  `proxy.Configuration` holds them. The next scan uses whatever an operator changed.
- **Report the addresses that don't answer too**, with `isUp` false. That is how the server learns that a device is gone. An
  address that never answered creates nothing.
- **Write whole hosts.** `WriteAsync` with a `ZabbixProxyDiscoveredHost` adds the row that closes the address, without which the
  server waits and does nothing.
- **Losing the store is harmless.** `DiscoveryStore` is in memory. After a restart, the next scan reports everything again, and
  the server matches it to the hosts it has.

## See it work

```text
127.0.0.12: reactor-02 acme-7100
127.0.0.11: reactor-01 acme-7100
127.0.0.13: no answer
```

Within a few seconds, *Data collection > Hosts* lists `reactor-01` and `reactor-02`, in the group *Site 01 devices*, with the
template *Acme 7100*, monitored by `site-gateway`. Stop the stand-in devices, and a minute later both are disabled. Start them, and
the next scan enables them again (not on 8.0.0, as above).

## What the server does with your rows

These follow from how the server treats discovery data. Each was checked against a Zabbix 7.0.33 server.

| What you send | What happens |
| --- | --- |
| Two devices on one address | One host. The address is the identity in a rule, and the last name wins. |
| A new name for a known address | The discovered service changes. The Zabbix host keeps its name. |
| A name with characters Zabbix doesn't allow | Each is replaced by `_`: `bad/na:me` becomes `bad_na_me`. |
| A `dns` that isn't a valid DNS name | The row is dropped, and only the server's log says so. |
| A rule that is disabled, or another proxy's | The rows are dropped, and the proxy is still answered `success`. |
| Rows sent before the server loaded a new rule | Dropped the same way. The next scan repairs it. |
| An address outside the rule's range | Accepted, but see below. |

### When your source is a list, not a range

A hypervisor, a DHCP server or a CMDB gives you devices rather than addresses to scan. Report them the same way, with one
difference to know. Zabbix has two kinds of discovery event, for a *service* (one slot on one address) and for a *host* (all of
them). Zabbix 7.0.33 and 8.0.0 update a host only once the rule's whole range has been reported, and 7.4.17 after each address. A
list rarely covers a range, so after a device's first event you can't count on host events.

Service events always come. The actions above filter on a check, which only service events have, so they work for a list as they
are. Two rules for a list:

- Remember the devices of the last run, and report one that left the list with `isUp` false. Nobody else will.
- Don't use the condition *Discovery object = Device* in your actions.

## Before production

- **Encrypt the uplink** with `WithPsk` ([TLS and PSK](../sdk/14-tls-and-psk.md)). Anyone who can speak as the proxy can create hosts
  through your actions.
- **Treat what devices answer as untrusted.** A device chooses its own name. Check it against a pattern before you report it.
- **Host the proxy** with `AddZabbixActiveProxy`, for logging and health checks
  ([In an application with a host](../sdk/11-proxies.md#in-an-application-with-a-host)).

## Clean up

Keep the objects if you go on to the next guide. Otherwise:

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    Environment.GetEnvironmentVariable("ZABBIX_URL")!,
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

await zabbix.Actions
    .Where(a => a.Name.In("Add Acme devices", "Disable lost Acme devices"))
    .DeleteAsync();
await zabbix.NetworkDiscoveryRules.Where(r => r.Name == "Acme devices").DeleteAsync();
foreach (string host in new[] { "reactor-01", "reactor-02" })
    if (await zabbix.Hosts.ByName(host).ExistsAsync())
        await zabbix.Hosts.ByName(host).DeleteAsync();
await zabbix.Templates.ByName("Acme 7100").DeleteAsync();
await zabbix.TemplateGroups.Where(g => g.Name == "Site 01 templates").DeleteAsync();
await zabbix.HostGroups.ByName("Site 01 devices").DeleteAsync();
await zabbix.Proxies.ByName("site-gateway").DeleteAsync();
```

Next: [Poll devices Zabbix can't reach](protocol-gateway.md), which collects from the hosts this guide creates.

Related: [11. Proxies](../sdk/11-proxies.md) · [Discover from inside a host](../sdk/08-custom-items.md#answer-a-discovery-item) ·
[The CustomProxy sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/CustomProxy)
