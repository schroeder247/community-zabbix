// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

// Asks a server for its status and queue on its trapper port, as the web frontend does.
const string Usage = """
    Usage: dotnet run --project samples/AskServer

    Set ZABBIX_SERVER to the server's trapper address (localhost on the lab) and ZABBIX_API_TOKEN to a super admin's API
    token. For a server on another machine, name a certificate its trapper accepts too, since the token never goes in
    clear: ZABBIX_TLS_CERT_FILE, ZABBIX_TLS_KEY_FILE and ZABBIX_TLS_CA_FILE.
    """;
string? server = Environment.GetEnvironmentVariable("ZABBIX_SERVER");
string? token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN");
string? certificateFile = Environment.GetEnvironmentVariable("ZABBIX_TLS_CERT_FILE");
string? keyFile = Environment.GetEnvironmentVariable("ZABBIX_TLS_KEY_FILE");
string? authorityFile = Environment.GetEnvironmentVariable("ZABBIX_TLS_CA_FILE");
if (server is null
    || token is null
    || (certificateFile is not null && (keyFile is null || authorityFile is null)))
{
    await Console.Error.WriteLineAsync(Usage);
    return 2;
}

// The token goes over TLS, or unencrypted only to a server on this machine: for any other server,
// give the files of a certificate the trapper accepts, as an agent's TLSCertFile, TLSKeyFile and
// TLSCAFile name them.
try
{
    ZabbixWireClientBuilder builder = ZabbixWireClient.CreateBuilder()
        .WithServer(server)
        .WithToken(token);
    if (certificateFile is not null)
        builder = builder.WithCertificate(certificateFile, keyFile!, authorityFile!);

    await using ZabbixWireClient wire = builder.Build();
    await wire.PingAsync();
    Console.WriteLine($"Connected to {server}: the trapper answers");

    ZabbixServerStatus status = await wire.GetStatusAsync();
    Console.WriteLine(
        $"Zabbix {status.Version}: {status.EnabledHostCount} hosts and {status.EnabledItemCount} items enabled, {status.RequiredPerformance:F1} new values per second");
    foreach (ZabbixProxyLoad proxy in status.Proxies)
    {
        Console.WriteLine(
            $"proxy {proxy.ProxyId}: {proxy.EnabledHostCount} hosts, {proxy.RequiredPerformance:F1} new values per second");
    }

    foreach (ZabbixQueueDelays row in await wire.GetQueueAsync(ZabbixQueueOverview.ByItemType))
    {
        Console.WriteLine(
            $"item type {row.ItemType}: {row.Delay5} overdue 5-10 s, {row.Delay600} over 10 min");
    }

    return 0;
}
catch (Exception failure)
    when (failure is ZabbixRefusedException
        or IOException or System.Net.Sockets.SocketException or TimeoutException)
{
    // The server refused the request, as it does a token that isn't a super admin's, or the trapper
    // can't be reached.
    await Console.Error.WriteLineAsync($"failed: {failure.Message}");
    return 1;
}
