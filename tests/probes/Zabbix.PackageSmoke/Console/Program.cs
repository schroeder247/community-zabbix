// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;

// The API client through both of its doors, answered by the fake API, then what the process ran on. The first argument is
// the version tools/Test-ZbxPackages.ps1 packed.
string packed = args.Length == 1 ? args[0] : throw new ArgumentException("usage: Zabbix.PackageSmoke.Console <packed version>");

var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, new[] { new ZabbixHost { HostId = 10084, HostName = "web-01" } });

// The client's own builder, as a console application builds one.
await using (ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build())
{
    IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.ListAsync(q => q.Output = [ZabbixHostFields.HostName]);
    Graph.Check(hosts is [{ HostName: "web-01" }], "the builder's client read the host the fake API answered");
}

// The service collection's door, in a container that validates every registration as it is built.
var services = new ServiceCollection();
services.AddZabbixClient("p").UseFakeApi(api);
await using (ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }))
{
    IReadOnlyList<ZabbixHost> hosts = await provider.GetRequiredKeyedService<ZabbixClient>("p").Hosts.ListAsync(q => q.Output = [ZabbixHostFields.HostName]);
    Graph.Check(hosts is [{ HostName: "web-01" }], "the container's client read the host the fake API answered");
}

Graph.Check(api.Calls.Count(call => call.Method == ZabbixApiMethod.HostGet) == 2, "the fake API recorded both host.get calls");
return Graph.Report(packed);
