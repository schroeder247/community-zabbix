// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>The login contract, generated; its two records are hand-written for the layering <see cref="ZabbixLoginParameters"/> gives.</summary>
[JsonSerializable(typeof(ZabbixLoginParameters))]
[JsonSerializable(typeof(ZabbixLoginUser))]
internal sealed partial class ZabbixLoginJson : JsonSerializerContext
{
}
