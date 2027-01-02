// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Community.Zabbix;

// Sends one value to a trapper item, as zabbix_sender does.
// args: [host] [key] [value]. The host and the trapper item must exist on the server: the LabSetup
// sample creates the defaults.
string host = args is [{ } named, ..] ? named : "sample-web-01";
string key = args is [_, { } asked, ..] ? asked : "app.requests";
long value = 42;
if (Environment.GetEnvironmentVariable("ZABBIX_SERVER") is not { } server
    || (args is [_, _, { } given, ..]
        && !long.TryParse(given, CultureInfo.InvariantCulture, out value)))
{
    await Console.Error.WriteLineAsync("""
        Usage: dotnet run --project samples/SendValues [-- <host> [<key> [<value>]]]

        Set ZABBIX_SERVER to the server's trapper address (localhost on the lab). Without arguments the program sends 42
        to the trapper item app.requests of the host sample-web-01. The value is a whole number.
        """);
    return 2;
}

try
{
    await using var wire = new ZabbixWireClient(server);
    ZabbixSenderResponse sent = await wire.SendAsync(host, new ZabbixItemKey<long>(key), value);

    Console.WriteLine(
        $"Sent {value} to {key} of {host} at {server}: processed {sent.Processed}, failed {sent.Failed} of {sent.Total}");
    if (sent.Failed == 0)
        return 0;

    // The server counts and doesn't say why. These are the reasons there are.
    await Console.Error.WriteLineAsync($"""
        The server refused the value. Either it has no host {host}, the host has no trapper item {key}, the item's allowed
        hosts don't admit this address, or the item is seconds old and the server hasn't loaded it yet.
        """);
    return 1;
}
catch (Exception failure)
    when (failure is ZabbixRefusedException
        or IOException or System.Net.Sockets.SocketException or TimeoutException)
{
    // The trapper can't be reached, or it closed the connection.
    await Console.Error.WriteLineAsync($"failed: {failure.Message}");
    return 1;
}
