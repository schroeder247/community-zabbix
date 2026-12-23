// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
// What each callback is, by a name that reads better than its Func in this project's own code. The public surface is the Func.
global using ZabbixPassiveProxyConfigurationCallback = System.Func<Community.Zabbix.ZabbixProxyConfiguration, Community.Zabbix.ZabbixProxyConfiguration, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<Community.Zabbix.ZabbixProxyConfigurationVerdict>>;
global using ZabbixProxyDataCallback = System.Func<Community.Zabbix.ZabbixProxyConfiguration, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<Community.Zabbix.ZabbixProxyDataPage?>>;
global using ZabbixProxyTaskCallback = System.Func<Community.Zabbix.ZabbixProxyTask, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<Community.Zabbix.ZabbixProxyTaskResult?>>;
