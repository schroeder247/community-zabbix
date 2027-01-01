// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Binds a Get- command's <c>-Key</c>, which selects as <c>-Name</c> does: a key with an unescaped <c>*</c> or <c>?</c> is a
/// pattern and binds as written, and any other key is read by the SDK's item key grammar at binding, so a key Zabbix
/// cannot read (<c>a[b</c>) is the engine's <c>ParameterArgumentTransformationError</c> before the command calls the server.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixItemKeyPatternAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        return input switch
        {
            null => null,
            string text => new[] { Checked(text) },
            IEnumerable many => many.Cast<object?>().Select(item => Checked(Text(item))).ToArray(),
            _ => new[] { Checked(Text(input)) },
        };
    }

    private static string Text(object? item) => (item is PSObject wrapped ? wrapped.BaseObject : item) switch
    {
        null => string.Empty,
        string text => text,
        ZabbixItemKey key => key.ToString(),
        _ => LanguagePrimitives.ConvertTo<string>(item),
    };

    // A pattern as written; an exact key only when the grammar reads it.
    private static string Checked(string written)
    {
        ZabbixNamePattern pattern = ZabbixNamePattern.Parse(written);
        if (pattern.HasWildcard || ZabbixItemKey.TryParse(pattern.Literal, out _)) return written;
        throw new ArgumentTransformationMetadataException(
            $"'{written}' is not an item key Zabbix can read: a key is letters, digits, '_', '-' and '.', then its parameters in brackets; write * or ? to match keys as a pattern.");
    }
}
