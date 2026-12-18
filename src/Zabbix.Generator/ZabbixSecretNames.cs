// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.Generator;

/// <summary>
/// The rule that makes a field a secret: what a cmdlet's parameter takes as a <c>SecureString</c>, a builder never takes,
/// and a configuration export redacts. One rule for both emitters, so the module's parameters and the SDK's redaction
/// can't disagree on a field.
/// </summary>
internal static class ZabbixSecretNames
{
    // A secret is a name that ENDS in what it holds, in either spelling Zabbix uses (passwd: user.update, mediatype), or
    // a private key's PEM content (private_key: a SAML user directory's sp_private_key), or an SNMPv1 or SNMPv2c community
    // (community, snmp_community), a password in all but name.
    // Anchored, so a name that only mentions one is not a secret: token_url is an OAuth URL, tokenid/tokens_status an id and a flag, and tls_psk_identity a public label the peer presents,
    // not the key — the hand-written Set-ZbxAutoregistration and Start-Zbx*Agent type it a plain string too; and an SSH
    // check's privatekey is the name of its key file, not the key.
    // ModuleShapeTests.SecretName is the same rule for the reflective sweep, over the parameters' names.
    private static readonly Regex s_secretName = new(@"(password|passwd|passphrase|secret|apikey|psk|token|private_key|community)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Whether a field holds a secret, by its wire name or its member name.</summary>
    /// <param name="field">The field.</param>
    public static bool IsSecret(FieldDescription field) => s_secretName.IsMatch(field.Wire) || s_secretName.IsMatch(field.Name);
}
