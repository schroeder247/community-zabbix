// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
#:project ../../src/Zabbix.Sdk/Zabbix.Sdk.csproj
using Community.Zabbix;

// dotnet run WatchGroup.cs -- [group]: prints each new value of the group's hosts, every 10
// seconds, until Ctrl+C.
string group = args.Length > 0 ? args[0] : "Zabbix servers";
string endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL") ?? "http://localhost:8080/";
if (Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN") is not { } token)
{
    await Console.Error.WriteLineAsync(
        "Set ZABBIX_API_TOKEN to an API token, and ZABBIX_URL to the frontend's address unless it's http://localhost:8080/.");
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

await using var zabbix = new ZabbixClient(new Uri(endpoint), token);
Console.WriteLine(
    $"Watching the host group '{group}' at {endpoint}, a read every 10 seconds. Press Ctrl+C to stop.");
await using ZabbixWatcher watcher = zabbix.HostGroups.ByName(group)
    .Watch(new ZabbixWatchPlan(TimeSpan.FromSeconds(10)));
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
    Console.WriteLine(
        $"stopped: {watcher.SucceededPollCount} reads, {watcher.FailedPollCount} failed");
}

return 0;
