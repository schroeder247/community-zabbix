// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
// What each callback is, by a name that reads better than its Func in this project's own code. The public surface is the Func.
global using ZabbixExchangeCallback = System.Func<System.ReadOnlyMemory<byte>, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<System.ReadOnlyMemory<byte>>>;
global using ZabbixItemCallback = System.Func<Community.Zabbix.ZabbixItemKey, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<Community.Zabbix.ZabbixAgentAnswer>>;
global using ZabbixNotificationCallback = System.Func<System.ReadOnlyMemory<byte>, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask>;
global using ZabbixStoreFactory = System.Func<System.IServiceProvider, Community.Zabbix.ZabbixStorePolicy<Community.Zabbix.ZabbixValue>, Microsoft.Extensions.Logging.ILoggerFactory, System.TimeProvider, System.Diagnostics.Metrics.IMeterFactory?, Community.Zabbix.ZabbixStore<Community.Zabbix.ZabbixValue>>;
