// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

// Polls a host group's items every 30 seconds and prints each new value until you press Ctrl+C.
// args: [group]. Without one, "Zabbix servers", the group of the server's own host, which every new
// server has.
string group = args is [{ } named, ..] ? named : "Zabbix servers";
string? endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL");
string? token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN");
if (endpoint is null || token is null)
{
    await Console.Error.WriteLineAsync("""
        Usage: dotnet run --project samples/WatchValues [-- <host group>]

        Set ZABBIX_URL to the frontend's address (http://localhost:8080/ on the lab) and ZABBIX_API_TOKEN to an API token.
        """);
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

await using var zabbix = new ZabbixClient(endpoint, token);
if (await zabbix.HostGroups.FindByNameAsync(group) is null)
{
    await Console.Error.WriteLineAsync($"The server at {endpoint} has no host group '{group}'.");
    return 1;
}

Console.WriteLine(
    $"Watching the host group '{group}' at {endpoint}, a read every 30 seconds. Press Ctrl+C to stop.");
await using ZabbixWatcher watcher = zabbix.HostGroups.ByName(group)
    .Watch(new ZabbixWatchPlan(TimeSpan.FromSeconds(30)));
try
{
    await foreach (ZabbixValue value in watcher.WithCancellation(stop.Token))
    {
        Console.WriteLine(
            $"{value.Clock.ToLocalTime():T}  {value.HostName}  {value.Key} = {value.Value}");
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    // Ctrl+C.
}

Console.WriteLine(
    $"Stopped after {watcher.SucceededPollCount} reads, {watcher.FailedPollCount} failed.");
return 0;
