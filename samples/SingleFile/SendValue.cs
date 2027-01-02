// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
#:project ../../src/Zabbix.Wire/Zabbix.Wire.csproj
using Community.Zabbix;

// dotnet run SendValue.cs -- <host> <key> <value>: sends one value to a trapper item, as
// zabbix_sender does.
if (args.Length != 3)
{
    await Console.Error.WriteLineAsync("Usage: dotnet run SendValue.cs -- <host> <key> <value>");
    return 2;
}

// port 10051 unless you name another
string server = Environment.GetEnvironmentVariable("ZABBIX_SERVER") ?? "localhost";
using var wire = new ZabbixWireClient(server);

ZabbixSenderResponse sent = await wire.SendAsync(
    args[0],
    new ZabbixItemKey<string>(args[1]),
    args[2]);
Console.WriteLine($"processed {sent.Processed}, failed {sent.Failed}");
return sent.Failed == 0 ? 0 : 1;
