// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
// What each callback is, by a name that reads better than its Func in this project's own code. The public surface is the Func.
global using ZabbixExchangeCallback = System.Func<System.ReadOnlyMemory<byte>, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<System.ReadOnlyMemory<byte>>>;
global using ZabbixItemCallback = System.Func<Community.Zabbix.ZabbixItemKey, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<Community.Zabbix.ZabbixAgentAnswer>>;
global using ZabbixNotificationCallback = System.Func<System.ReadOnlyMemory<byte>, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask>;
global using ZabbixPeerResolverCallback = System.Func<string, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<System.Collections.Generic.IReadOnlyList<System.Net.IPAddress>>>;
global using ZabbixProxyDataCallback = System.Func<Community.Zabbix.ZabbixProxyConfiguration, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<Community.Zabbix.ZabbixProxyDataPage?>>;
global using ZabbixProxyTaskCallback = System.Func<Community.Zabbix.ZabbixProxyTask, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<Community.Zabbix.ZabbixProxyTaskResult?>>;
global using ZabbixRequestCallback = System.Func<Community.Zabbix.ZabbixRequest, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<System.ReadOnlyMemory<byte>>>;
// The tests name the requests, parameters, filters and searches they check; a caller's lambda doesn't (ADR 0021).
global using Community.Zabbix.Requests;
