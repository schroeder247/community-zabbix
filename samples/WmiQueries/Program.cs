// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using WmiQueries;

// A passive agent that answers WMI through the named queries of queries.json: win.wmi.get[<query>]
// as a JSON array for dependent items, and win.wmi.discovery[<query>] as discovery rows, a macro
// per property. The examples: the system (os); IIS's worker processes with their application pools
// in the command line (iisPools), which Zabbix's proc.* keys can't match on Windows; and a DNS
// server's zones and A records (dnsZones, dnsRecords). Set "machine" to ask another machine, with
// ZABBIX_WMI_USER and ZABBIX_WMI_PASSWORD unless the agent's own account may.
if (!OperatingSystem.IsWindows())
{
    await Console.Error.WriteLineAsync(
        "WmiQueries reads Windows Management Instrumentation: run it on Windows.");
    return 1;
}

WmiSettings settings = WmiSettings.Load(Path.Combine(AppContext.BaseDirectory, "queries.json"));

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

// The one peer that may poll this agent: the Zabbix server or proxy, by its address or DNS name
// (ServerPeer.cs).
string? server = Environment.GetEnvironmentVariable("ZABBIX_SERVER");
await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder(Environment.MachineName)
    .AllowServer(server)
    .AddItems(new WmiItems(settings, WmiReader.For(settings)))
    .Build();

Console.WriteLine(
    $"Answering win.wmi.get[<query>] and win.wmi.discovery[<query>] on port 10050 to {server ?? "this machine only: set ZABBIX_SERVER to the address of the server or proxy that polls"}. Press Ctrl+C to stop.");
await agent.RunAsync(stop.Token);
Console.WriteLine("Stopped.");
return 0;
