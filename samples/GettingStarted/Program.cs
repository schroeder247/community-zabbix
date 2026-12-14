// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;

// The program docs/GETTING-STARTED.md builds step by step. It creates and deletes objects, so run it against a lab server.
// args: <frontend address> <token file> <trapper address> [name prefix]
var endpoint = new Uri(args[0]);                               // https://zabbix.example/
string token = (await File.ReadAllTextAsync(args[1])).Trim();  // zabbix.token
string trapper = args[2];                                      // zabbix.example:10051
string prefix = args.Length > 3 ? args[3] : "";

// Ctrl+C, or a server that takes no value for two minutes, ends the wait to send, and the objects are deleted all the same.
using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2));
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

await using var zabbix = new ZabbixClient(endpoint, token);
Console.WriteLine($"Zabbix API {await zabbix.GetApiVersionAsync()}");

string hostName = prefix + "gs-web-01";
ulong groupId = await zabbix.HostGroups.CreateAsync(prefix + "Getting started");
ulong hostId = await zabbix.Hosts.CreateAsync(hostName, [groupId]);
ZabbixItemKey<ulong> requests = new("app.requests");                 // the item's key, and the type of its values
await zabbix.Items.CreateAsync(hostId, requests, ZabbixItemType.Trapper, item =>
{
    item.Name = "Requests";
    item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")];   // who may send to it
});
Console.WriteLine($"created {hostName} ({hostId})");

try
{
    var hosts = await zabbix.Hosts.GetAsync(q =>
    {
        q.Filter.HostName = [hostName];
        q.Output = [ZabbixHostFields.HostId, ZabbixHostFields.HostName];
    });
    foreach (ZabbixHost host in hosts)
        Console.WriteLine($"host:   {host.HostId} {host.HostName}");

    var items = await zabbix.Items.GetAsync(q => q.HostIds = [hostId]);
    Console.WriteLine($"items:  {string.Join(", ", items.Select(i => i.Key))}");

    await using var wire = new ZabbixWireClient(trapper);
    ZabbixSenderResponse sent;
    try
    {
        do
        {
            sent = await wire.SendAsync(hostName, requests, 42UL, stop.Token);
            if (sent.Processed == 0) await Task.Delay(TimeSpan.FromSeconds(5), stop.Token);
        }
        while (sent.Processed == 0);
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        Console.WriteLine("sent:   the server took no value: check the host's name, the item, and its TrapperHosts");
        return;
    }
    Console.WriteLine($"sent:   processed={sent.Processed} failed={sent.Failed}");

    for (int attempt = 0; attempt < 30; attempt++)
    {
        if (await zabbix.Hosts[hostName].FindLastAsync(requests) is { } last)
        {
            Console.WriteLine($"read:   {last.Value} at {last.Clock:u}");
            break;
        }

        await Task.Delay(TimeSpan.FromSeconds(1));
    }

    try
    {
        await zabbix.HostGroups.CreateAsync(prefix + "Getting started");
    }
    catch (ZabbixApiException duplicate)
    {
        Console.WriteLine($"error:  {duplicate.Kind}: {duplicate.Message}");
    }
}
finally
{
    await zabbix.Hosts.DeleteAsync(hostId);
    await zabbix.HostGroups.DeleteAsync(groupId);
    Console.WriteLine("deleted");
}
