// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
#:project ../../src/Zabbix.Sdk/Zabbix.Sdk.csproj
using Community.Zabbix;

// dotnet run ListHosts.cs: the server's API version, then every host with its status.
string endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL") ?? "http://localhost:8080/";
if (Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN") is not { } token)
{
    await Console.Error.WriteLineAsync("Set ZABBIX_API_TOKEN to an API token, and ZABBIX_URL to the frontend's address unless it's http://localhost:8080/.");
    return 2;
}

await using var zabbix = new ZabbixClient(new Uri(endpoint), token);
Console.WriteLine($"Zabbix API {await zabbix.GetApiVersionAsync()}");

var hosts = await zabbix.Hosts.ListAsync(q => q.Output = [ZabbixHostFields.HostName, ZabbixHostFields.Status]);
foreach (ZabbixHost host in hosts)
    Console.WriteLine($"{host.HostName}: {host.Status}");
return 0;
