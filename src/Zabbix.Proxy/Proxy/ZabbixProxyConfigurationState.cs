// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Proxy;

/// <summary>What a passive proxy answers the server's <c>proxy config</c> with, before the configuration arrives (<c>zbx_recv_proxyconfig</c>).</summary>
internal sealed record ZabbixProxyConfigurationState(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("session")] string Session,
    [property: JsonPropertyName("config_revision")] long ConfigurationRevision,
    [property: JsonPropertyName("proxy_secrets_provider")] int ProxySecretsProvider,
    [property: JsonPropertyName("hostmap_revision")] long? HostmapRevision);
