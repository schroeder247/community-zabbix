// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>One evaluated trigger expression.</summary>
public sealed record ZabbixExpressionResult
{
    /// <summary>Initializes a result.</summary>
    /// <param name="expression">The expression as sent.</param>
    /// <param name="value">1 true, 0 false; <see langword="null"/> when it did not evaluate.</param>
    /// <param name="error">Why it did not evaluate.</param>
    public ZabbixExpressionResult(string? expression, int? value, string? error)
    {
        Expression = expression;
        Value = value;
        Error = error;
    }

    /// <summary>Gets the expression as sent.</summary>
    [JsonPropertyName("expression")]
    public string? Expression { get; init; }

    /// <summary>Gets 1 for true and 0 for false; <see langword="null"/> when the expression did not evaluate.</summary>
    [JsonPropertyName("value")]
    public int? Value { get; init; }

    /// <summary>Gets why the expression did not evaluate.</summary>
    [JsonPropertyName("error")]
    public string? Error { get; init; }

    /// <summary>Whether the expression is true.</summary>
    public bool IsTrue => Value == 1;
}
