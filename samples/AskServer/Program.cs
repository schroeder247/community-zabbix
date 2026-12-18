// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

// Asks a server for its status and queue on its trapper port, as the web frontend does.
string server = Environment.GetEnvironmentVariable("ZABBIX_SERVER") ?? "zbx-server-01";
string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")
    ?? throw new InvalidOperationException("Set ZABBIX_API_TOKEN to a super admin's API token.");

// The token goes over TLS, or unencrypted only to a server on this machine: for any other server, give the files of a
// certificate the trapper accepts, as an agent's TLSCertFile, TLSKeyFile and TLSCAFile name them.
ZabbixWireClientBuilder builder = ZabbixWireClient.CreateBuilder()
    .WithServer(server)
    .WithToken(token);
if (Environment.GetEnvironmentVariable("ZABBIX_TLS_CERT_FILE") is { } certificateFile)
{
    builder = builder.WithCertificate(certificateFile,
        Environment.GetEnvironmentVariable("ZABBIX_TLS_KEY_FILE") ?? throw new InvalidOperationException("Set ZABBIX_TLS_KEY_FILE beside ZABBIX_TLS_CERT_FILE."),
        Environment.GetEnvironmentVariable("ZABBIX_TLS_CA_FILE") ?? throw new InvalidOperationException("Set ZABBIX_TLS_CA_FILE beside ZABBIX_TLS_CERT_FILE."));
}

await using ZabbixWireClient wire = builder.Build();
await wire.PingAsync();

ZabbixServerStatus status = await wire.GetStatusAsync();
Console.WriteLine($"Zabbix {status.Version}: {status.EnabledHostCount} hosts and {status.EnabledItemCount} items enabled, {status.RequiredPerformance:F1} new values per second");
foreach (ZabbixProxyLoad proxy in status.Proxies)
    Console.WriteLine($"proxy {proxy.ProxyId}: {proxy.EnabledHostCount} hosts, {proxy.RequiredPerformance:F1} new values per second");

foreach (ZabbixQueueDelays row in await wire.GetQueueAsync(ZabbixQueueOverview.ByItemType))
    Console.WriteLine($"item type {row.ItemType}: {row.Delay5} overdue 5-10 s, {row.Delay600} over 10 min");
