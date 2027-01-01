// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// A secret a builder's record names but never holds: the parameter takes a user macro (<c>{$SNMP_COMMUNITY}</c>), whose
/// secret value the server keeps, and refuses anything else. A builder's record is printed, piped and kept in variables,
/// so the text of a secret does not belong in it.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixSecretMacroAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        // An empty cell of a row, and a read record's empty field, name no secret.
        if (input is null or "") return null;
        if (input is ZabbixMacroName name) return name.ToString();
        // The braces are required here, as they are nowhere else: a bare 'public' is a community, not the macro {$PUBLIC}.
        if (input is string text && text.Trim() is ['{', '$', .., '}'] macro && ZabbixMacroName.TryParse(macro, out ZabbixMacroName parsed)) return parsed.ToString();
        throw new ArgumentTransformationMetadataException("a secret is given as the user macro that holds it, such as {$SNMP_COMMUNITY}: store the text with New-ZbxUserMacro -Type Secret");
    }
}
