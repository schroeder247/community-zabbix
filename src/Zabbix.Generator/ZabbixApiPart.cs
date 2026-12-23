// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>Which assembly's share of the API is being emitted.</summary>
internal enum ZabbixApiPart
{
    /// <summary>The records, enums, requests and the capability table (Zabbix.Api).</summary>
    Models,

    /// <summary>The id types (Zabbix.Abstractions), so the wire client and the agent take the same ids the API does.</summary>
    Ids,

    /// <summary>The clients and the aggregate (Zabbix).</summary>
    Clients,
}
