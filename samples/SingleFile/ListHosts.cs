// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
#:project ../../src/Zabbix.Sdk/Zabbix.Sdk.csproj
using Community.Zabbix;

// dotnet run ListHosts.cs: the server's API version, then every host with its status.
string endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL") ?? "http://localhost:8080/";
string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN") ?? throw new InvalidOperationException("Set ZABBIX_API_TOKEN to an API token.");

await using var zabbix = new ZabbixClient(new Uri(endpoint), token);
Console.WriteLine($"Zabbix API {await zabbix.GetApiVersionAsync()}");

var hosts = await zabbix.Hosts.GetAsync(q => q.Output = [ZabbixHostFields.HostName, ZabbixHostFields.Status]);
foreach (ZabbixHost host in hosts)
    Console.WriteLine($"{host.HostName}: {host.Status}");
