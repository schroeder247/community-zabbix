// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// A Boolean a record gives by property name (<c>Set-ZbxItem -FollowRedirects</c>) from text, as an <c>Import-Csv</c> row
/// carries every column: <c>True</c>/<c>False</c>/<c>1</c>/<c>0</c> (any case, spaces around ignored) bind as that value,
/// and an empty cell binds as <see langword="null"/>, so the field is not sent. PowerShell's binder converts no text to a
/// <see cref="Nullable{Boolean}"/>, so without this a row's <c>False</c> bound nothing, silently, and the object kept the
/// server's value whatever the column said. Any other text is refused, the record's binding error. A
/// <see cref="bool"/> or a number passes through to the binder as it is.
/// </summary>
/// <remarks>
/// The switch parameters' own form is <see cref="ZabbixSwitchTextAttribute"/>; a <see cref="Nullable{Boolean}"/> needs no
/// unbinding afterwards, because <see langword="null"/> is its "not given".
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixBooleanTextAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        if ((inputData is PSObject wrapped ? wrapped.BaseObject : inputData) is not string text) return inputData;
        return text.Trim().ToUpperInvariant() switch
        {
            "TRUE" or "1" => true,
            "FALSE" or "0" => false,
            "" => null,
            _ => throw new ArgumentTransformationMetadataException($"'{text}' is not a Boolean: give True, False, 1 or 0"),
        };
    }
}
