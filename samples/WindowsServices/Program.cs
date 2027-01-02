// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using WindowsServices;

// A passive agent that answers win.service.discovery and win.service.state[<name>], and restarts
// the services named in ZABBIX_RESTARTABLE_SERVICES when Zabbix runs the command "restart-service
// <name>" on this host. README.md says what keeps the restart safe, and which account to run the
// agent as.
if (!OperatingSystem.IsWindows())
{
    await Console.Error.WriteLineAsync(
        "WindowsServices reads and restarts Windows services: run it on Windows.");
    return 1;
}

// The one peer that may poll this agent, and so the one that may ask it for a restart: the Zabbix
// server or proxy, by its address or DNS name (ServerPeer.cs).
string? server = Environment.GetEnvironmentVariable("ZABBIX_SERVER");
TimeProvider time = TimeProvider.System;
RestartPolicy? restarts = RestartPolicy.FromList(
    Environment.GetEnvironmentVariable("ZABBIX_RESTARTABLE_SERVICES"),
    new ServiceRestarter(),
    time,
    line => Console.WriteLine($"{time.GetUtcNow():u} {line}"));

ZabbixPassiveAgentBuilder builder = ZabbixPassiveAgent.CreateBuilder(Environment.MachineName)
    .AllowServer(server)
    .AddItems(new ServiceItems(restarts?.Services ?? []));
if (restarts is not null)
{
    // Restarts are taken over the host's pre-shared key only: with a key set, the agent refuses
    // unencrypted connections.
    string? identity = Environment.GetEnvironmentVariable("ZABBIX_PSK_IDENTITY");
    string? keyFile = Environment.GetEnvironmentVariable("ZABBIX_PSK_FILE");
    if (identity is null || keyFile is null || !File.Exists(keyFile))
    {
        await Console.Error.WriteLineAsync("""
            ZABBIX_RESTARTABLE_SERVICES names services to restart, and restarts are taken over the host's pre-shared key only.
            Set ZABBIX_PSK_IDENTITY to the key's identity and ZABBIX_PSK_FILE to the file that holds the key, in hex.
            """);
        return 2;
    }

    builder
        .AllowPsk(identity, Convert.FromHexString((await File.ReadAllTextAsync(keyFile)).Trim()))
        .AddItem("system.run", restarts.AnswerAsync)
        .Configure(o =>
        {
            // The first gate: one exact AllowKey line per service; the default
            // DenyKey=system.run[*] follows them.
            foreach (string rule in restarts.KeyRules)
                o.KeyRules.Add(rule);
        });
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

await using ZabbixPassiveAgent agent = builder.Build();
Console.WriteLine(
    $"Answering win.service.discovery and win.service.state[<name>] on port 10050 to {server ?? "this machine only: set ZABBIX_SERVER to the address of the server or proxy that polls"}. Press Ctrl+C to stop.");
Console.WriteLine(restarts is null
    ? "Restarts are off: ZABBIX_RESTARTABLE_SERVICES names no service."
    : $"Restarts are on, over the pre-shared key only, for: {string.Join(", ", restarts.Services)}.");
await agent.RunAsync(stop.Token);
Console.WriteLine("Stopped.");
return 0;
