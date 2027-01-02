// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

// Reads one item from an agent, as zabbix_get does. The agent must allow this address in its Server
// setting. args: [agent] [key]. Without arguments, the lab's agent, which listens on port 10060 of
// this machine.
string agent = args is [{ } named, ..] ? named : "localhost:10060";
string key = args is [_, { } asked, ..] ? asked : "system.uname";

await using var wire = new ZabbixWireClient();
try
{
    ZabbixAgentAnswer answer = await wire.GetAgentItemAsync(agent, key);
    Console.WriteLine(
        answer.IsSupported
            ? $"{key} at {agent}: {answer.Value}"
            : $"{key} at {agent} is not supported: {answer.Error}");
    return answer.IsSupported ? 0 : 1;
}
catch (Exception failed)
    when (failed is System.Net.Sockets.SocketException or IOException or TimeoutException)
{
    // No agent listens there, or it closed the connection: an agent hangs up on an address its
    // Server setting doesn't list.
    await Console.Error.WriteLineAsync($"""
        {key} at {agent}: {failed.Message}
        Usage: dotnet run --project samples/ReadAgentItem [-- <agent>[:<port>] [<key>]]
        """);
    return 1;
}
