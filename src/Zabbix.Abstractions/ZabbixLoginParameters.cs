// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>The <c>user.login</c> parameters, asking for the user record (<c>userData</c>). Its text form never carries the password.</summary>
/// <remarks>
/// Hand-written beside the generated <c>ZabbixUserLoginRequest</c> and <c>ZabbixAuthenticatedUser</c> for the layering:
/// the session credential lives in Abstractions, so a credential is written against the contracts alone (ADR 0006), and
/// Abstractions sits below <c>Community.Zabbix.Api</c>, which references it, so it cannot see the generated model. The
/// same reason holds for <see cref="ZabbixLoginUser"/> and <see cref="ZabbixLoginJson"/>.
/// </remarks>
/// <param name="UserName">The user.</param>
/// <param name="Password">The password.</param>
internal sealed record ZabbixLoginParameters(
    [property: JsonPropertyName("username")] string UserName,
    [property: JsonPropertyName("password"), ZabbixSecret] string Password)
{
    /// <summary>Ask for the user record rather than the bare session id, so the login can see <c>mfaid</c>.</summary>
    [JsonPropertyName("userData")]
    public bool UserData { get; init; } = true;

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{nameof(ZabbixLoginParameters)} {{ UserName = {UserName} }}");
}
