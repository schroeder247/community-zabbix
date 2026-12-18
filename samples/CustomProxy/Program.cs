// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;
using CustomProxy;

// An active proxy that checks websites from an inventory of its own. Run it once with --setup, which creates through the
// API (ZABBIX_URL, ZABBIX_API_TOKEN) the proxy, a host "sites" it monitors, and the host's discovery rule sites.discovery
// with its item and trigger prototypes. Then run it with no argument: it takes its configuration from the server
// (ZABBIX_SERVER), answers the rule from inventory.json, checks each discovered item on its own interval, and uploads the
// values. README.md has the steps.
string proxyName = Environment.GetEnvironmentVariable("ZABBIX_PROXY_NAME") ?? "sites-proxy";
Inventory inventory = Inventory.Load(Path.Combine(AppContext.BaseDirectory, "inventory.json"));

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

if (args is ["--setup"])
{
    string endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL")
        ?? throw new InvalidOperationException("Set ZABBIX_URL to the frontend's address.");
    string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")
        ?? throw new InvalidOperationException("Set ZABBIX_API_TOKEN to an API token.");
    await using var zabbix = new ZabbixClient(endpoint, token);
    SetupResult created = await Setup.RunAsync(zabbix, new SetupNames(proxyName, "Sites", "sites"),
        TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), stop.Token);
    Console.WriteLine($"created proxy {proxyName} ({created.ProxyId}), and host sites ({created.HostId}) with its rule ({created.RuleId})");
    return 0;
}

string server = Environment.GetEnvironmentVariable("ZABBIX_SERVER")
    ?? throw new InvalidOperationException("Set ZABBIX_SERVER to the server's address.");
using HttpClient http = SiteChecks.CreateClient();
ZabbixItemDictionary table = SiteChecks.CreateTable(inventory, http, TimeProvider.System);

// The proxy's values come from its own checks, not its trapper: the trapper listens on a free loopback port only.
await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder(proxyName)
    .WithServer(server)
    .Listen(IPAddress.Loopback, 0)
    .AllowPeer(IPAddress.Loopback)
    .Build();
await proxy.StartAsync(stop.Token);

var scheduler = new CheckScheduler(() => proxy.Configuration, table, proxy.Store ?? throw new InvalidOperationException("The proxy has no store."),
    TimeProvider.System, TimeZoneInfo.Local);
try
{
    await scheduler.RunAsync(stop.Token);
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    // Ctrl+C: the proxy sends what it holds as it stops.
}

await proxy.StopAsync();
return 0;
