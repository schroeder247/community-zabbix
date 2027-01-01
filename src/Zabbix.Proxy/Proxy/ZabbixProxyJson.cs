// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;
using Community.Zabbix.Protocol;

namespace Community.Zabbix.Proxy;

/// <summary>The proxy protocol's JSON context.</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, NumberHandling = JsonNumberHandling.AllowReadingFromString, Converters = [typeof(ZabbixIdNumberConverter)])]
[JsonSerializable(typeof(ZabbixProxyConfigurationRequest))]
[JsonSerializable(typeof(ZabbixProxyConfigurationState))]
[JsonSerializable(typeof(ZabbixProxyDataRequest))]
[JsonSerializable(typeof(ZabbixProxyTasksAnswer))]
[JsonSerializable(typeof(ZabbixProxyResponse))]
[JsonSerializable(typeof(ZabbixProxyDiscoveryItem))]
[JsonSerializable(typeof(ZabbixProxyAutoregistrationItem))]
[JsonSerializable(typeof(ZabbixProxyAvailabilityItem))]
[JsonSerializable(typeof(ZabbixProxyHostAvailabilityItem))]
[JsonSerializable(typeof(ZabbixProxyTaskResult))]
[JsonSerializable(typeof(IReadOnlyList<ZabbixProxyDiscoveryItem>))]
[JsonSerializable(typeof(IReadOnlyList<ZabbixProxyAutoregistrationItem>))]
[JsonSerializable(typeof(IReadOnlyList<ZabbixProxyAvailabilityItem>))]
[JsonSerializable(typeof(IReadOnlyList<ZabbixProxyTaskResult>))]
[JsonSerializable(typeof(ZabbixProxyTask))]
[JsonSerializable(typeof(IReadOnlyList<ZabbixProxyTask>))]
internal sealed partial class ZabbixProxyJson : JsonSerializerContext
{
}
