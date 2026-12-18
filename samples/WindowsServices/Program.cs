// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using WindowsServices;

// A passive agent that answers win.service.discovery and win.service.state[<name>], and restarts the services named in
// ZABBIX_RESTARTABLE_SERVICES when Zabbix runs the command "restart-service <name>" on this host. README.md says what keeps
// the restart safe, and which account to run the agent as.
if (!OperatingSystem.IsWindows())
{
    await Console.Error.WriteLineAsync("WindowsServices reads and restarts Windows services: run it on Windows.");
    return 1;
}

// The one peer that may poll this agent, and so the one that may ask it for a restart: the Zabbix server or proxy, by its
// address or DNS name (ServerPeer.cs).
string? server = Environment.GetEnvironmentVariable("ZABBIX_SERVER");
TimeProvider time = TimeProvider.System;
RestartPolicy? restarts = RestartPolicy.FromList(Environment.GetEnvironmentVariable("ZABBIX_RESTARTABLE_SERVICES"),
    new ServiceRestarter(), time, line => Console.WriteLine($"{time.GetUtcNow():u} {line}"));

ZabbixPassiveAgentBuilder builder = ZabbixPassiveAgent.CreateBuilder(Environment.MachineName)
    .AllowServer(server)
    .AddItems(new ServiceItems(restarts?.Services ?? []));
if (restarts is not null)
{
    // Restarts are taken over the host's pre-shared key only: with a key set, the agent refuses unencrypted connections.
    string identity = Environment.GetEnvironmentVariable("ZABBIX_PSK_IDENTITY")
        ?? throw new InvalidOperationException("Restarts need the host's pre-shared key: set ZABBIX_PSK_IDENTITY and ZABBIX_PSK_FILE.");
    string keyFile = Environment.GetEnvironmentVariable("ZABBIX_PSK_FILE")
        ?? throw new InvalidOperationException("Restarts need the host's pre-shared key: set ZABBIX_PSK_FILE to the file that holds it, in hex.");

    builder
        .AllowPsk(identity, Convert.FromHexString((await File.ReadAllTextAsync(keyFile)).Trim()))
        .AddItem("system.run", restarts.AnswerAsync)
        .Configure(o =>
        {
            // The first gate: one exact AllowKey line per service; the default DenyKey=system.run[*] follows them.
            foreach (string rule in restarts.KeyRules) o.KeyRules.Add(rule);
        });
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

await using ZabbixPassiveAgent agent = builder.Build();
await agent.RunAsync(stop.Token);
return 0;
