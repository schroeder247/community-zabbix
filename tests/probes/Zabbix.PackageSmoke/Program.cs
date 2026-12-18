// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using Community.Zabbix;
using Community.Zabbix.Storage.EntityFrameworkCore;

// One public type of each package, compiled against the package and loaded from it: each assembly's informational
// version must be the version tools/Test-ZbxPackages.ps1 packed (its first argument), so no other copy was restored.
Type[] types =
[
    typeof(ZabbixClientOptions),                         // Community.Zabbix.Abstractions
    typeof(ZabbixHost),                                  // Community.Zabbix.Api
    typeof(ZabbixClient),                                // Community.Zabbix.Sdk
    typeof(IZabbixConnectionBuilder),                    // Community.Zabbix.Wire
    typeof(Community.Zabbix.ZabbixComponentHealthCheck), // Community.Zabbix.Agent
    typeof(ZabbixDotNetApplicationOptions),              // Community.Zabbix.Agent.DotNet
    typeof(ZabbixPluginOptions),                         // Community.Zabbix.Agent.Plugins
    typeof(ZabbixEntityFrameworkStore<>),                // Community.Zabbix.Agent.Storage.EntityFrameworkCore
    typeof(ZabbixConnectorEndpointConventionBuilder),    // Community.Zabbix.Proxy
    typeof(Community.Zabbix.Testing.FakeZabbixApi),      // Community.Zabbix.Testing
    typeof(Community.Zabbix.Testing.FakeZabbixServer),   // Community.Zabbix.Testing.Server
];

string expected = args.Length == 1 ? args[0] : throw new ArgumentException("usage: Zabbix.PackageSmoke <packed version>");
int wrong = 0;
foreach (Assembly assembly in types.Select(type => type.Assembly).Distinct())
{
    string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
    bool matches = version == expected || version.StartsWith(expected + "+", StringComparison.Ordinal);
    Console.WriteLine($"{assembly.GetName().Name} {version}{(matches ? "" : $": expected {expected}")}");
    if (!matches) wrong++;
}

Console.WriteLine(wrong == 0 ? "package smoke: ok" : $"package smoke: {wrong} assemblies at another version");
return wrong == 0 ? 0 : 1;
