// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

// ZabbixHost.DiscoveryData arrived in Zabbix 7.4 and the project names a 7.0 server (ZabbixServerVersion), so the
// analyzer Community.Zabbix.Api ships reports ZBX2001 on the next line. tools/Test-ZbxPackages.ps1 requires that warning.
var host = new ZabbixHost { HostId = 10084, HostName = "web-01" };
Console.WriteLine(host.DiscoveryData is null);
