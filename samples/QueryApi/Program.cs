// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;

// Lists every host through the JSON-RPC API, then the latest values of the first one.
string endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL") ?? "https://zabbix.example/";
string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")
    ?? throw new InvalidOperationException("Set ZABBIX_API_TOKEN to an API token.");

// Behind an HTTP proxy, set ZABBIX_HTTP_PROXY: the client is then built with WithProxy, which keeps the SDK's own handler
// settings (its connection lifetime, which follows DNS).
string? proxy = Environment.GetEnvironmentVariable("ZABBIX_HTTP_PROXY");
await using ZabbixClient zabbix = proxy is null
    ? new ZabbixClient(endpoint, token)
    : ZabbixClient.CreateBuilder()
        .WithEndpoint(new Uri(endpoint))
        .WithToken(token)
        .WithProxy(new WebProxy(proxy))
        .Build();
Console.WriteLine($"Zabbix API {await zabbix.GetApiVersionAsync()}");

var hosts = await zabbix.Hosts.GetAsync(q => q.Output = [ZabbixHostFields.HostId, ZabbixHostFields.HostName, ZabbixHostFields.VisibleName]);
foreach (ZabbixHost host in hosts)
    Console.WriteLine(host.VisibleName);

if (hosts is [{ HostName: { } first }, ..])
{
    await foreach (ZabbixValue value in zabbix.Hosts[first].GetLatestAsync())
        Console.WriteLine($"{value.Key} = {value.Value}");
}
