// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;
using Community.Zabbix.Requests;

// Creates on a lab server what the other samples send to and answer for: the host group "SDK
// samples", a host for each kind of sample with its items, and the proxies. Run it again at any
// time: it creates what's missing and leaves the rest. With --cleanup it deletes them. Every name
// starts with "sample", so nothing of the server's own is touched. args: [--address
// <this machine's address, as the server reaches it>] | --cleanup
const string Usage = """
    Usage: dotnet run --project samples/LabSetup [-- --address <address> | --cleanup]

      (no argument)        Create the host group, the hosts with their items, and the active proxy.
      --address <address>  Also create what the server connects to: the passive proxy and the passive agent's host,
                           at this machine's address as the server reaches it (the Docker network's gateway on the lab).
      --cleanup            Delete everything this program creates.

    Set ZABBIX_URL to the frontend's address (http://localhost:8080/ on the lab) and ZABBIX_API_TOKEN to an API token.
    """;

string? endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL");
string? token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN");
bool cleanup = args is ["--cleanup"];
string? address = args is ["--address", { } named] ? named : null;
if (endpoint is null || token is null || (args.Length > 0 && !cleanup && address is null))
{
    await Console.Error.WriteLineAsync(Usage);
    return 2;
}

const string Group = "SDK samples";
const string ActiveProxy = "sample_site";
const string PassiveProxy = "sample_dmz";
const string ProxiedHost = "sample-branch-01";
const string PassivelyProxiedHost = "sample-dmz-01";
const int PassiveProxyPort = 10053;
const string PassiveAgentHost = "sample-passive-01";
const string ProblemHost = "sample-web-01";
const string ProblemName = "Many requests on sample-web-01";

// Who may send to the trapper items and rules: any address, which is right only on a lab server.
// Left out, Zabbix 8.0 takes values only from its own machine, and a server in a container sees
// yours arrive from the container network.
IPNetwork[] anyone = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")];

// What each sample needs on the server. An active item is one the server hands an active agent to
// answer; a trapper item takes what a sender or a push agent sends; a trapper rule takes a push
// agent's discovery rows.
SampleHost[] hosts =
[
    new(
        "sample-web-01",
        "SendValues, PushAgent, ActiveAgent, RelayHost, ProxyHost's intake and the single-file programs",
        [
            new("app.requests", ZabbixItemType.Trapper, ZabbixItemValueType.Unsigned),
            new("app.memory", ZabbixItemType.Trapper, ZabbixItemValueType.Unsigned, Units: "B"),
            new(
                "app.version",
                ZabbixItemType.ZabbixActive,
                ZabbixItemValueType.Character,
                Delay: "30s"),
            new(
                "app.disk.free[/]",
                ZabbixItemType.ZabbixActive,
                ZabbixItemValueType.Unsigned,
                Delay: "30s",
                Units: "B"),
        ]),
    new(
        "sample-orders-01",
        "AppMetrics",
        [
            new(
                "orders.duration.p95[eu]",
                ZabbixItemType.ZabbixActive,
                ZabbixItemValueType.Float,
                Delay: "1m",
                Units: "s"),
            new(
                "orders.duration.count[eu]",
                ZabbixItemType.ZabbixActive,
                ZabbixItemValueType.Unsigned,
                Delay: "1m"),
            new(
                "dotnet.meter.discovery[Orders]",
                ZabbixItemType.ZabbixActive,
                ZabbixItemValueType.Text,
                Delay: "1m"),
            new(
                "orders.queue.discovery",
                ZabbixItemType.ZabbixActive,
                ZabbixItemValueType.Text,
                Delay: "1m"),
        ]),
    new(
        "sample-push-01",
        "PushWorker",
        [
            new("app.memory", ZabbixItemType.Trapper, ZabbixItemValueType.Unsigned, Units: "B"),
            new("orders.placed", ZabbixItemType.Trapper, ZabbixItemValueType.Unsigned),
            new("dotnet.health.status", ZabbixItemType.Trapper, ZabbixItemValueType.Unsigned),
            new(
                "dotnet.health.status[order-desk]",
                ZabbixItemType.Trapper,
                ZabbixItemValueType.Unsigned),
            new(
                "dotnet.health.duration[order-desk]",
                ZabbixItemType.Trapper,
                ZabbixItemValueType.Float,
                Units: "s"),
            new("dotnet.health.report", ZabbixItemType.Trapper, ZabbixItemValueType.Text),
            new(
                "dotnet.health.discovery",
                ZabbixItemType.Trapper,
                ZabbixItemValueType.Text,
                IsRule: true),
            new(
                "dotnet.meter.discovery[Orders]",
                ZabbixItemType.Trapper,
                ZabbixItemValueType.Text,
                IsRule: true),
            new(
                "dotnet.meter.discovery[Orders,orders.placed]",
                ZabbixItemType.Trapper,
                ZabbixItemValueType.Text,
                IsRule: true),
        ]),
    new(
        "sample-worker-01",
        "WorkerService",
        [
            new(
                "app.version",
                ZabbixItemType.ZabbixActive,
                ZabbixItemValueType.Character,
                Delay: "30s"),
            new(
                "dotnet.process.cpu.count",
                ZabbixItemType.ZabbixActive,
                ZabbixItemValueType.Unsigned,
                Delay: "1m"),
        ]),
];

await using var zabbix = new ZabbixClient(endpoint, token);
try
{
    Console.WriteLine($"Connected to {endpoint}: Zabbix API {await zabbix.GetApiVersionAsync()}");
    if (cleanup)
        await CleanUpAsync();
    else
        await SetUpAsync();
    return 0;
}
catch (Exception failed) when (failed is ZabbixApiException or HttpRequestException)
{
    // The server's own words, or the network's: a token without the rights to create hosts, an
    // address with no frontend.
    await Console.Error.WriteLineAsync($"failed:   {failed.Message}");
    return 1;
}

async Task SetUpAsync()
{
    ZabbixHostGroupId groupId;
    if (await zabbix.HostGroups.FindByNameAsync(Group) is { GroupId: { } found })
    {
        groupId = found;
        Console.WriteLine($"exists:   host group {Group}");
    }
    else
    {
        groupId = await zabbix.HostGroups.CreateAsync(Group);
        Console.WriteLine($"created:  host group {Group}");
    }

    foreach (SampleHost host in hosts)
        await EnsureHostAsync(host, groupId, configure: null);

    // A trigger the SendValues sample fires with its 42, so that the TriageProblems sample has a
    // problem to list.
    if (await zabbix.Triggers.Where(t => t.Name == ProblemName).AnyAsync())
    {
        Console.WriteLine($"exists:   trigger {ProblemName}");
    }
    else
    {
        await zabbix.Triggers.CreateAsync(
            ProblemName,
            $"last(/{ProblemHost}/app.requests)>40",
            trigger => trigger.Severity = ZabbixSeverity.High);
        Console.WriteLine(
            $"created:  trigger {ProblemName} (High), which fires while app.requests is over 40");
    }

    // The active proxy, and a host it monitors: what a sender gives the proxy for that host, the
    // proxy uploads.
    ZabbixProxyId proxyId = await EnsureProxyAsync(
        ActiveProxy,
        ZabbixProxyOperatingMode.Active,
        configure: null);
    var proxied = new SampleHost(
        ProxiedHost,
        "ProxyHost",
        [new("app.requests", ZabbixItemType.Trapper, ZabbixItemValueType.Unsigned)]);
    await EnsureHostAsync(proxied, groupId, request =>
    {
        request.MonitoredBy = ZabbixMonitoredBy.Proxy;
        request.ProxyId = proxyId;
    });

    if (address is null)
    {
        Console.WriteLine(
            $"skipped:  proxy {PassiveProxy}, its host {PassivelyProxiedHost} and host {PassiveAgentHost}, which the server connects to: add --address <this machine>");
    }
    else
    {
        ZabbixProxyId passiveId = await EnsureProxyAsync(
            PassiveProxy,
            ZabbixProxyOperatingMode.Passive,
            proxy =>
            {
                proxy.Address = address;
                proxy.Port = PassiveProxyPort;
            });
        var behind = new SampleHost(
            PassivelyProxiedHost,
            "PassiveProxyHost",
            [new("app.requests", ZabbixItemType.Trapper, ZabbixItemValueType.Unsigned)]);
        await EnsureHostAsync(behind, groupId, request =>
        {
            request.MonitoredBy = ZabbixMonitoredBy.Proxy;
            request.ProxyId = passiveId;
        });

        // The passive agent's host has an agent interface, where the server polls it, and an item
        // for the server to poll.
        var polled = new SampleHost(
            PassiveAgentHost,
            "PassiveAgent",
            [
                new(
                    "app.version",
                    ZabbixItemType.Zabbix,
                    ZabbixItemValueType.Character,
                    Delay: "30s")
            ]);
        await EnsureHostAsync(
            polled,
            groupId,
            request => request.Interfaces = [ZabbixInterface.Agent(address)]);
    }

    Console.WriteLine(
        "The server takes new hosts and items into its cache within its CacheUpdateFrequency, 10 seconds by default.");
}

async Task EnsureHostAsync(
    SampleHost host,
    ZabbixHostGroupId groupId,
    Action<ZabbixHostCreateRequest>? configure)
{
    ZabbixHostId hostId;
    if (await zabbix.Hosts.FindByNameAsync(host.Name) is { HostId: { } found })
    {
        hostId = found;
        Console.WriteLine($"exists:   host {host.Name}");
    }
    else
    {
        hostId = await zabbix.Hosts.CreateAsync(host.Name, [groupId], request =>
        {
            request.Description = $"Created by the LabSetup sample for {host.UsedBy}.";
            configure?.Invoke(request);
        });
        Console.WriteLine($"created:  host {host.Name}, for {host.UsedBy}");
    }

    // The host's interface, when it has one: a polled item names it.
    ZabbixHost withInterfaces = await zabbix.Hosts
        .Where(h => h.HostId == hostId)
        .Include(h => h.Interfaces)
        .SingleAsync();
    ZabbixHostInterfaceId? interfaceId =
        withInterfaces.Interfaces is [{ InterfaceId: { } first }, ..]
            ? first
            : null;

    HashSet<string> keys =
    [
        .. (await zabbix.Items.Where(i => i.HostId == hostId).ToListAsync())
            .Select(item => $"{item.Key}")
    ];
    keys.UnionWith(
        (await zabbix.DiscoveryRules.Where(r => r.HostId == hostId).ToListAsync())
            .Select(rule => $"{rule.Key}"));
    foreach (SampleItem item in host.Items)
    {
        if (keys.Contains(item.Key))
            continue;
        ZabbixItemKey key = ZabbixItemKey.Parse(item.Key);
        if (item.IsRule)
        {
            await zabbix.DiscoveryRules.CreateAsync(hostId, item.Key, item.Type, key, request =>
            {
                if (item.Type == ZabbixItemType.Trapper)
                    request.TrapperHosts = [.. anyone];
            });
        }
        else
        {
            await zabbix.Items.CreateAsync(
                hostId,
                item.Key,
                item.Type,
                key,
                item.ValueType,
                request =>
                {
                    if (item.Delay is not null)
                        request.Delay = ZabbixInterval.Parse(item.Delay);
                    if (item.Units is not null)
                        request.Units = item.Units;
                    if (item.Type == ZabbixItemType.Zabbix)
                        request.InterfaceId = interfaceId;
                    if (item.Type == ZabbixItemType.Trapper)
                        request.TrapperHosts = [.. anyone];
                });
        }

        Console.WriteLine(
            $"created:    {(item.IsRule ? "discovery rule" : "item")} {item.Key} ({TypeName(item.Type)})");
    }
}

async Task<ZabbixProxyId> EnsureProxyAsync(
    string name,
    ZabbixProxyOperatingMode mode,
    Action<ZabbixProxyCreateRequest>? configure)
{
    if (await zabbix.Proxies.FindByNameAsync(name) is { ProxyId: { } found })
    {
        Console.WriteLine($"exists:   proxy {name}");
        return found;
    }

    ZabbixProxyId created = await zabbix.Proxies.CreateAsync(name, mode, configure ?? (_ => { }));
    Console.WriteLine($"created:  proxy {name} ({mode})");
    return created;
}

// The item types as the frontend names them.
static string TypeName(ZabbixItemType type) => type switch
{
    ZabbixItemType.Trapper => "Zabbix trapper",
    ZabbixItemType.ZabbixActive => "Zabbix agent (active)",
    ZabbixItemType.Zabbix => "Zabbix agent",
    _ => type.ToString(),
};

// Hosts first: a proxy that monitors a host, or a group that is a host's only one, can't be
// deleted.
async Task CleanUpAsync()
{
    foreach (string name in hosts
        .Select(host => host.Name)
        .Append(ProxiedHost)
        .Append(PassivelyProxiedHost)
        .Append(PassiveAgentHost))
    {
        if (await zabbix.Hosts.FindByNameAsync(name) is not { HostId: { } hostId })
            continue;
        await zabbix.Hosts.DeleteAsync(hostId);
        Console.WriteLine($"deleted:  host {name}");
    }

    foreach (ZabbixProxy proxy in await zabbix.Proxies
        .Where(p => p.Name.In(ActiveProxy, PassiveProxy))
        .ToListAsync())
    {
        await zabbix.Proxies.DeleteAsync(proxy.ProxyId!.Value);
        Console.WriteLine($"deleted:  proxy {proxy.Name}");
    }

    if (await zabbix.HostGroups.FindByNameAsync(Group) is { GroupId: { } groupId })
    {
        if (await zabbix.Hosts.Where(h => h.GroupId == groupId).AnyAsync())
        {
            Console.WriteLine(
                $"kept:     host group {Group}, which holds hosts this program didn't create");
        }
        else
        {
            await zabbix.HostGroups.DeleteAsync(groupId);
            Console.WriteLine($"deleted:  host group {Group}");
        }
    }

    Console.WriteLine("Nothing of the samples is left on the server.");
}

/// <summary>A host a sample reports for, and the samples that use it.</summary>
internal sealed record SampleHost(string Name, string UsedBy, SampleItem[] Items);

/// <summary>An item, or a discovery rule, the host has.</summary>
internal sealed record SampleItem(
    string Key,
    ZabbixItemType Type,
    ZabbixItemValueType ValueType,
    string? Delay = null,
    string? Units = null,
    bool IsRule = false);
