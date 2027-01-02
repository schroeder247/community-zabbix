// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;
using Microsoft.Extensions.Logging;

// Listens on port 10050 and answers the polls of a server, or of anything that reads an agent as
// zabbix_get does. Only the addresses you name may poll it: this machine, and each address or
// network given as an argument. args: [peer ...], such as 172.18.0.0/16, the Docker network a lab
// server polls from.
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

ZabbixItemKey<string> version = new("app.version");

// The agent's listener says through its logger where it listens, and which peer it turned away.
using ILoggerFactory loggers =
    LoggerFactory.Create(logging => logging.AddSimpleConsole(console => console.SingleLine = true));

ZabbixPassiveAgentBuilder builder = ZabbixPassiveAgent.CreateBuilder("sample-passive-01")
    .UseLogging(loggers)
    .AllowPeer(IPAddress.Loopback)
    .AddItem(version, () => "2.4.1");
foreach (string peer in args)
{
    if (IPNetwork.TryParse(peer, out IPNetwork network))
    {
        builder.AllowPeer(network);
    }
    else if (IPAddress.TryParse(peer, out IPAddress? address))
    {
        builder.AllowPeer(address);
    }
    else
    {
        await Console.Error.WriteLineAsync($"""
            '{peer}' is not an address or a network.
            Usage: dotnet run --project samples/PassiveAgent [-- <address or network that may poll> ...]
            """);
        return 2;
    }
}

await using ZabbixPassiveAgent agent = builder.Build();

Console.WriteLine(
    $"Answering {version} to {string.Join(", ", args.Prepend("127.0.0.1"))}. Press Ctrl+C to stop.");
await agent.RunAsync(stop.Token);
Console.WriteLine("Stopped.");
return 0;
