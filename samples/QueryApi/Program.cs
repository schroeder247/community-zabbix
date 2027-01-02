// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;

// Lists every host through the JSON-RPC API, then ten of the latest values of the server's own
// host.
string? endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL");
string? token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN");
if (endpoint is null || token is null)
{
    await Console.Error.WriteLineAsync("""
        Usage: dotnet run --project samples/QueryApi

        Set ZABBIX_URL to the frontend's address (http://localhost:8080/ on the lab) and ZABBIX_API_TOKEN to an API token.
        Behind an HTTP proxy, set ZABBIX_HTTP_PROXY to the proxy's address too.
        """);
    return 2;
}

// Behind an HTTP proxy, set ZABBIX_HTTP_PROXY: the client is then built with WithProxy, which keeps
// the SDK's own handler settings (its connection lifetime, which follows DNS).
try
{
    string? proxy = Environment.GetEnvironmentVariable("ZABBIX_HTTP_PROXY");
    await using ZabbixClient zabbix = proxy is null
        ? new ZabbixClient(endpoint, token)
        : ZabbixClient.CreateBuilder()
            .WithEndpoint(new Uri(endpoint))
            .WithToken(token)
            .WithProxy(new WebProxy(proxy))
            .Build();
    Console.WriteLine($"Connected to {endpoint}: Zabbix API {await zabbix.GetApiVersionAsync()}");

    var hosts = await zabbix.Hosts
        .Select(host => new { host.HostName, host.VisibleName })
        .ToListAsync();
    Console.WriteLine($"{hosts.Count} host(s):");
    foreach (var host in hosts.OrderBy(host => host.VisibleName, StringComparer.OrdinalIgnoreCase))
        Console.WriteLine($"  {host.VisibleName}");

    // The server's own host has values on every server; a server without it shows its first host's.
    string? shown = hosts.Any(host => host.HostName == "Zabbix server")
        ? "Zabbix server"
        : hosts.Select(host => host.HostName).FirstOrDefault();
    if (shown is not null)
    {
        Console.WriteLine($"The latest values of {shown}, ten at most:");
        await foreach (ZabbixValue value in zabbix.Hosts.ByName(shown)
            .EnumerateLastValuesAsync()
            .Take(10))
        {
            Console.WriteLine($"  {value.Key} = {value.Value}");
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
