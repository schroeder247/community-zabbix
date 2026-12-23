// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Represents one expression of a global regular expression as the server sends it: a row of an <c>active checks</c>
/// reply's <c>regexp</c>, which repeats the name for each. The flag and the type are the API's numbers.
/// </summary>
internal sealed record ZabbixGlobalRegularExpressionRow(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("expression")] string Expression,
    [property: JsonPropertyName("expression_type")] int ExpressionType,
    [property: JsonPropertyName("exp_delimiter")] string? Delimiter,
    [property: JsonPropertyName("case_sensitive")] int CaseSensitive);
