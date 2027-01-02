// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;
using CustomProxy;

// An active proxy that checks websites from an inventory of its own. Run it once with --setup,
// which creates through the API (ZABBIX_URL, ZABBIX_API_TOKEN) the proxy, a host it monitors, and
// the host's discovery rule sites.discovery with its item and trigger prototypes; a second --setup
// creates only what's missing. Then run it with no argument: it takes its configuration from the
// server (ZABBIX_SERVER), answers the rule from inventory.json, checks each discovered item on its
// own interval, and uploads the values. --cleanup deletes what --setup created. README.md has the
// steps.
const string Usage = """
    Usage: dotnet run --project samples/CustomProxy -- --setup      Create the proxy, its host and the host's rule.
           dotnet run --project samples/CustomProxy                 Run the proxy until Ctrl+C.
           dotnet run --project samples/CustomProxy -- --cleanup    Delete what --setup created.

    --setup and --cleanup need ZABBIX_URL, the frontend's address (http://localhost:8080/ on the lab), and
    ZABBIX_API_TOKEN, an API token. The proxy needs ZABBIX_SERVER, the server's trapper address (localhost on the lab).
    ZABBIX_PROXY_NAME names another proxy than sample_sites, and ZABBIX_PROXY_HOST another host than sample-sites.
    """;
var names = new SetupNames(
    Environment.GetEnvironmentVariable("ZABBIX_PROXY_NAME") ?? "sample_sites",
    "SDK samples/Sites",
    Environment.GetEnvironmentVariable("ZABBIX_PROXY_HOST") ?? "sample-sites");
Inventory inventory = Inventory.Load(Path.Combine(AppContext.BaseDirectory, "inventory.json"));

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

if (args is ["--setup"] or ["--cleanup"])
{
    if (Environment.GetEnvironmentVariable("ZABBIX_URL") is not { } endpoint
        || Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN") is not { } token)
    {
        await Console.Error.WriteLineAsync(Usage);
        return 2;
    }

    await using var zabbix = new ZabbixClient(endpoint, token);
    if (args is ["--cleanup"])
    {
        IReadOnlyList<string> deleted = await Setup.RemoveAsync(zabbix, names, stop.Token);
        foreach (string what in deleted)
            Console.WriteLine($"deleted: {what}");
        Console.WriteLine(
            deleted.Count == 0
                ? $"Nothing to delete at {endpoint}."
                : $"Nothing of the sample is left at {endpoint}.");
        return 0;
    }

    SetupResult setup = await Setup.RunAsync(
        zabbix,
        names,
        TimeSpan.FromMinutes(10),
        TimeSpan.FromMinutes(1),
        stop.Token);
    foreach (string what in setup.Created)
        Console.WriteLine($"created: {what}");
    Console.WriteLine(setup.Created.Count == 0
        ? $"Nothing to create at {endpoint}: the proxy {names.Proxy}, the host {names.Host} and its rule are there."
        : "The server takes a new proxy into its cache within its CacheUpdateFrequency, 10 seconds by default.");
    return 0;
}

if (args.Length > 0 || Environment.GetEnvironmentVariable("ZABBIX_SERVER") is not { } server)
{
    await Console.Error.WriteLineAsync(Usage);
    return 2;
}

using HttpClient http = SiteChecks.CreateClient();
ZabbixItemDictionary table = SiteChecks.CreateTable(inventory, http, TimeProvider.System);

// The proxy's values come from its own checks, not its trapper: the trapper listens on a free
// loopback port only.
await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder(names.Proxy)
    .WithServer(server)
    .Listen(IPAddress.Loopback, 0)
    .AllowPeer(IPAddress.Loopback)
    .Build();
await proxy.StartAsync(stop.Token);
Console.WriteLine(
    $"Proxy {names.Proxy} reports to {server} and checks {inventory.Sites.Count} site(s): {string.Join(", ", inventory.Sites.Select(site => site.Name))}. Press Ctrl+C to stop.");

// What the server said is in the proxy's status: its refusal with the reason, and the configuration
// once it gave one.
string? refusal = null;
int items = -1;
using ITimer report = TimeProvider.System.CreateTimer(
    _ =>
    {
        if (proxy.Status.LastRefusal is { } reason && reason != refusal)
        {
            Console.WriteLine(
                $"{DateTimeOffset.Now:T} the server refused the proxy: {refusal = reason}. Run --setup first.");
        }
        if (proxy.Status.LastConfigured is not null && proxy.Configuration.Items.Count != items)
        {
            Console.WriteLine(
                $"{DateTimeOffset.Now:T} the server gave the proxy {items = proxy.Configuration.Items.Count} item(s) to check");
        }
    },
    null,
    TimeSpan.FromSeconds(1),
    TimeSpan.FromSeconds(1));

var scheduler = new CheckScheduler(
    () => proxy.Configuration,
    table,
    proxy.Store ?? throw new InvalidOperationException("The proxy has no store."),
    TimeProvider.System,
    TimeZoneInfo.Local,
    value =>
        Console.WriteLine(
            $"{DateTimeOffset.Now:T} {value.Key} = {(value.IsSupported ? value.Value : $"not supported: {value.Value}")}"));
try
{
    await scheduler.RunAsync(stop.Token);
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    // Ctrl+C: the proxy sends what it holds as it stops.
}

await proxy.StopAsync();
Console.WriteLine($"Stopped after {proxy.Status.DeliveredCount} value(s) uploaded.");
return 0;
