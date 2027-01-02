// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Community.Zabbix;
using Community.Zabbix.Requests;

// Puts a host group in maintenance now, for a number of hours, then lists the maintenance periods
// that are active. During the maintenance, Zabbix keeps collecting data but sends no problem
// notifications for the group's hosts. args: <host group> [hours] | --cleanup, which deletes every
// maintenance this program created.
const string Marker = "Created by the MaintenanceWindow sample.";
string? endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL");
string? token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN");
int hours = 2;
if (endpoint is null
    || token is null
    || args.Length is 0 or > 2
    || (args is [_, { } length]
        && !(int.TryParse(length, CultureInfo.InvariantCulture, out hours) && hours > 0)))
{
    await Console.Error.WriteLineAsync("""
        Usage: dotnet run --project samples/MaintenanceWindow -- <host group> [<hours>]
               dotnet run --project samples/MaintenanceWindow -- --cleanup

        Set ZABBIX_URL to the frontend's address (http://localhost:8080/ on the lab) and ZABBIX_API_TOKEN to an API token.
        The maintenance lasts 2 hours unless you name another length. --cleanup deletes the maintenances this program
        created, on any group.
        """);
    return 2;
}

try
{
    await using var zabbix = new ZabbixClient(endpoint, token);

    if (args is ["--cleanup"])
    {
        // The program's own maintenances carry its description: nothing else is deleted.
        var created = (await zabbix.Maintenances.ListAsync())
            .Where(maintenance => maintenance.Description == Marker)
            .ToList();
        foreach (ZabbixMaintenance maintenance in created)
        {
            await zabbix.Maintenances.DeleteAsync(maintenance.MaintenanceId!.Value);
            Console.WriteLine($"deleted: {maintenance.Name}");
        }

        Console.WriteLine($"{created.Count} maintenance(s) deleted");
        return 0;
    }

    string groupName = args[0];
    if (await zabbix.HostGroups.FindByNameAsync(groupName) is not { } group)
    {
        await Console.Error.WriteLineAsync(
            $"The server at {endpoint} has no host group '{groupName}'.");
        return 1;
    }

    // The server keeps a maintenance's times to the minute.
    DateTimeOffset now = DateTimeOffset.UtcNow;
    DateTimeOffset start = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));
    TimeSpan period = TimeSpan.FromHours(hours);

    // A maintenance is active between ActiveSince and ActiveTill, and only during its time periods:
    // here, one period that starts now and lasts as long.
    var request = new ZabbixMaintenanceCreateRequest(
        $"Patching {groupName} {now:yyyy-MM-dd HH:mm:ss}",
        start,
        start + period,
        [ZabbixMaintenancePeriod.OneTime(start, period)])
    {
        Groups = [new(group)],
        Description = Marker,
    };
    ZabbixMaintenanceId id = await zabbix.Maintenances.CreateAsync(request);
    Console.WriteLine($"created maintenance {id}: {groupName} until {start + period:u}");

    foreach (ZabbixMaintenance maintenance in await zabbix.Maintenances.ListAsync())
    {
        if (maintenance.ActiveSince <= DateTimeOffset.UtcNow
            && DateTimeOffset.UtcNow < maintenance.ActiveTill)
        {
            Console.WriteLine($"active:  {maintenance.Name} (until {maintenance.ActiveTill:u})");
        }
    }

    return 0;
}
catch (Exception failure) when (failure is ZabbixApiException or HttpRequestException)
{
    // The API refused the request, as it does a token it doesn't know, or the frontend can't be
    // reached.
    await Console.Error.WriteLineAsync($"failed: {failure.Message}");
    return 1;
}
