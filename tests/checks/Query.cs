// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Testing;
using System.Runtime.CompilerServices;

var server = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, new[]
{
    new ZabbixHost { HostId = 42, HostName = "web-01", HostGroups = [new ZabbixHostGroup { GroupId = 5 }] }
});
await using var client = ZabbixClient.CreateBuilder().UseFakeApi(server).Build();
var query = client.Hosts.Where(h => h.Status == ZabbixHostStatus.Enabled);
#if ANONYMOUS
var names = await query.Select(h => new { h.HostId, h.HostName }).ToListAsync();
#else
var names = await query.Select(h => new HostRow(h.HostId, h.HostName)).ToListAsync();
#endif
var groups = await query.Include(h => h.HostGroups).ToListAsync();
var calls = server.Calls.Where(c => c.Method == ZabbixApiMethod.HostGet).ToArray();
if (names.Count != 1 || names[0].HostName != "web-01" || names[0].HostId != (ZabbixHostId)42UL ||
    groups.Single().HostGroups?.Single().GroupId != (ZabbixHostGroupId)5UL || calls.Length != 2 ||
    !calls[0].Parameters.GetProperty("filter").TryGetProperty("status", out _) ||
    !calls[0].Parameters.GetProperty("output").EnumerateArray().Any(x => x.GetString() == "host") ||
    calls[1].Parameters.GetProperty("selectHostGroups").GetString() != "extend")
    throw new InvalidOperationException("Unexpected query or materialization");
if (RuntimeFeature.IsDynamicCodeCompiled) throw new InvalidOperationException("Run the native binary");
Console.WriteLine("Native query passed");

internal sealed record HostRow(ZabbixHostId? HostId, string? HostName);
