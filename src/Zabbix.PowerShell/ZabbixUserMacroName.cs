// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Normalizes a user macro's name as the shell writes it where the parameter is text, as Get-ZbxUserMacro's -Name, which
/// takes wildcards: <c>-Name backup_dir</c> selects <c>{$BACKUP_DIR}</c>. A name with no wildcard is spelled as
/// <see cref="ZabbixMacroName"/> spells it; one with a wildcard gets its braces and an upper-case name, its context kept
/// as written. A typed <c>-Macro</c> needs none of this: <see cref="ZabbixMacroName"/> reads the bare name itself.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixUserMacroNameAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        if (ZabbixPipedRecord.IsEmptyCell(input)) return input;
        return input switch
        {
            string text => Normalize(text),
            // Get-ZbxUserMacro -Name takes several: each element is a name as written.
            object?[] several when several.All(e => (e is PSObject p ? p.BaseObject : e) is string) =>
                several.Select(e => Normalize((string)(e is PSObject p ? p.BaseObject : e)!)).ToArray(),
            _ => input,
        };
    }

    /// <summary><paramref name="macro"/> in <c>{$NAME}</c> form.</summary>
    /// <param name="macro">The name as written.</param>
    public static string Normalize(string macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        string trimmed = macro.Trim();
        if (trimmed.IndexOfAny(['*', '?']) < 0) return ZabbixMacroName.TryParse(trimmed, out ZabbixMacroName typed) ? typed.ToString() : trimmed;
        if (trimmed.Length == 0 || trimmed.StartsWith('{')) return trimmed;
        string bare = trimmed.StartsWith('$') ? trimmed[1..] : trimmed;
        int colon = bare.IndexOf(':', StringComparison.Ordinal);
        string name = colon < 0 ? bare : bare[..colon];
        string context = colon < 0 ? string.Empty : bare[colon..];
        return "{$" + name.ToUpperInvariant() + context + "}";
    }
}
