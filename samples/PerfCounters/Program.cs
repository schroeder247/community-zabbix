// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using PerfCounters;

// A passive agent that answers Windows performance counters. win.perf.discovery[Processor] lists the category's instances
// as {#INSTANCE} rows; win.perf.get[Processor] answers every counter of every instance as one JSON document, which
// dependent item prototypes read with JSONPath, such as $['{#INSTANCE}']['% Processor Time']. Give win.perf.get a timeout
// of 5 s: a category's first read takes its second sample a second after the first.
if (!OperatingSystem.IsWindows())
{
    await Console.Error.WriteLineAsync("PerfCounters reads Windows performance counters: run it on Windows.");
    return 1;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

// The one peer that may poll this agent: the Zabbix server or proxy, by its address or DNS name (ServerPeer.cs).
await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder(Environment.MachineName)
    .AllowServer(Environment.GetEnvironmentVariable("ZABBIX_SERVER"))
    .AddItems(new CounterItems(TimeProvider.System))
    .Build();

await agent.RunAsync(stop.Token);
return 0;
