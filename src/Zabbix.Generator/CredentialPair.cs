// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// A user name and a password an object's requests carry as two fields, which its <c>New-</c> and <c>Set-</c> also take as one
/// <c>PSCredential</c> parameter (Learn, "Advisory Development Guidelines", AD03: a <c>Credential</c> parameter of type
/// <c>PSCredential</c>).
/// </summary>
/// <param name="Parameter">The credential parameter's name (<c>Credential</c>, <c>IpmiCredential</c>).</param>
/// <param name="User">The user name's wire field.</param>
/// <param name="Password">The password's wire field.</param>
internal sealed record CredentialPair(string Parameter, string User, string Password);
