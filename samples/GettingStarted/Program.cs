// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;

// The program docs/sdk/01-quickstart.md builds step by step: it creates a host with a trapper item,
// sends the item a value, reads the value back, and deletes what it created. It changes objects, so
// run it against a lab server. args: <frontend address> <token file> <trapper address> [name
// prefix], as the chapter runs it. Without arguments, the three come from ZABBIX_URL,
// ZABBIX_API_TOKEN (the token itself) and ZABBIX_SERVER.
const string Usage = """
    Usage: dotnet run --project samples/GettingStarted [-- <frontend address> <token file> <trapper address> [<name prefix>]]

    Without arguments, set ZABBIX_URL to the frontend's address (http://localhost:8080/ on the lab), ZABBIX_API_TOKEN to an
    API token, and ZABBIX_SERVER to the server's trapper address (localhost on the lab).
    """;

Uri endpoint;
string token, trapper, prefix = "";
if (args.Length is 3 or 4
    && Uri.TryCreate(args[0], UriKind.Absolute, out Uri? named)
    && File.Exists(args[1]))
{
    endpoint = named;                                      // https://zabbix.example/
    token = (await File.ReadAllTextAsync(args[1])).Trim(); // zabbix.token
    trapper = args[2];                                     // zabbix.example:10051
    if (args.Length == 4)
        prefix = args[3];
}
else if (args.Length == 0
    && Uri.TryCreate(
        Environment.GetEnvironmentVariable("ZABBIX_URL"),
        UriKind.Absolute,
        out Uri? fromEnvironment)
    && Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN") is { } secret
    && Environment.GetEnvironmentVariable("ZABBIX_SERVER") is { } server)
{
    (endpoint, token, trapper) = (fromEnvironment, secret, server);
}
else
{
    await Console.Error.WriteLineAsync(Usage);
    return 2;
}

// Ctrl+C, or a server that takes no value for two minutes, ends the wait to send, and the objects
// are deleted all the same.
using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2));
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

await using var zabbix = new ZabbixClient(endpoint, token);
Console.WriteLine($"Zabbix API {await zabbix.GetApiVersionAsync()}");

string hostName = prefix + "gs-web-01";
ZabbixItemKey<ulong> requests = new("app.requests"); // the item's key, and the type of its values

// What the program created so far, so that a failure half-way deletes it too.
ZabbixHostGroupId? groupId = null;
ZabbixHostId? hostId = null;
try
{
    groupId = await zabbix.HostGroups.CreateAsync(prefix + "Getting started");
    hostId = await zabbix.Hosts.CreateAsync(hostName, [groupId.Value]);
    await zabbix.Items.CreateAsync(hostId.Value, requests, ZabbixItemType.Trapper, item =>
    {
        item.Name = "Requests";
        // who may send to it
        item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")];
    });
    Console.WriteLine($"created {hostName} ({hostId})");

    var hosts = await zabbix.Hosts
        .Where(h => h.HostName == hostName)
        .ToListAsync();
    foreach (ZabbixHost host in hosts)
        Console.WriteLine($"host:   {host.HostId} {host.HostName}");

    var items = await zabbix.Items
        .Where(i => i.HostId == hostId.Value)
        .ToListAsync();
    Console.WriteLine($"items:  {string.Join(", ", items.Select(i => i.Key))}");

    // The server takes a new item into its cache within seconds, and refuses the value until then:
    // send until it's taken.
    await using var wire = new ZabbixWireClient(trapper);
    ZabbixSenderResponse sent;
    try
    {
        do
        {
            sent = await wire.SendAsync(hostName, requests, 42UL, stop.Token);
            if (sent.Processed == 0)
                await Task.Delay(TimeSpan.FromSeconds(5), stop.Token);
        }
        while (sent.Processed == 0);
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        Console.WriteLine(
            "sent:   the server took no value: check the host's name, the item, and its TrapperHosts");
        return 1;
    }
    Console.WriteLine($"sent:   processed={sent.Processed} failed={sent.Failed}");

    for (int attempt = 0; attempt < 30; attempt++)
    {
        if (await zabbix.Hosts.ByName(hostName).FindLastAsync(requests) is { } last)
        {
            Console.WriteLine($"read:   {last.Value} at {last.Clock:u}");
            break;
        }

        await Task.Delay(TimeSpan.FromSeconds(1));
    }

    // A second group of the same name: the server refuses it, and the exception says what kind of
    // refusal it is.
    try
    {
        await zabbix.HostGroups.CreateAsync(prefix + "Getting started");
    }
    catch (ZabbixApiException duplicate)
    {
        Console.WriteLine($"error:  {duplicate.Kind}: {duplicate.Message}");
    }

    return 0;
}
catch (ZabbixApiException refused)
{
    // Most often a group or a host of these names that an earlier run left: delete them, or pass a
    // name prefix.
    await Console.Error.WriteLineAsync($"failed: {refused.Kind}: {refused.Message}");
    return 1;
}
finally
{
    if (hostId is not null)
        await zabbix.Hosts.DeleteAsync(hostId.Value);
    if (groupId is not null)
        await zabbix.HostGroups.DeleteAsync(groupId.Value);
    Console.WriteLine(groupId is null ? "created nothing" : "deleted");
}
