// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Listening;

/// <summary>One key in a passive check request.</summary>
internal sealed record ZabbixPassiveCheckItem(
    [property: JsonPropertyName("key")] string? Key,
    [property: JsonPropertyName("timeout")] int? Timeout);
