// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Requests;

// Puts a host group in maintenance now, for a number of hours, then lists the maintenance periods that are active.
// During the maintenance, Zabbix keeps collecting data but sends no problem notifications for the group's hosts.
string endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL") ?? "https://zabbix.example/";
string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")
    ?? throw new InvalidOperationException("Set ZABBIX_API_TOKEN to an API token.");
string groupName = args.Length > 0 ? args[0] : "Linux servers";
int hours = args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 2;

await using var zabbix = new ZabbixClient(endpoint, token);

ZabbixHostGroup group = await zabbix.HostGroups[groupName].GetAsync();
DateTimeOffset start = DateTimeOffset.UtcNow;
TimeSpan length = TimeSpan.FromHours(hours);

// A maintenance is active between ActiveSince and ActiveTill, and only during its time periods: here, one period that
// starts now and lasts as long.
ZabbixMaintenanceId id = await zabbix.Maintenances.CreateAsync(new ZabbixMaintenanceCreateRequest(
    $"Patching {groupName} {start:yyyy-MM-dd HH:mm}", start, start + length,
    [new ZabbixMaintenanceTimePeriodRequest { TimePeriodType = ZabbixTimePeriodType.OneTime, StartDate = start, Period = length }])
{
    Groups = [new(group)],
    Description = "Created by the MaintenanceWindow sample.",
});
Console.WriteLine($"created maintenance {id}: {groupName} until {start + length:u}");

foreach (ZabbixMaintenance maintenance in await zabbix.Maintenances.GetAsync())
{
    if (maintenance.ActiveSince <= DateTimeOffset.UtcNow && DateTimeOffset.UtcNow < maintenance.ActiveTill)
        Console.WriteLine($"active:  {maintenance.Name} (until {maintenance.ActiveTill:u})");
}
