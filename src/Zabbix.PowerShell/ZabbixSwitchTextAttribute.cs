// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// A switch a record gives by property name (<c>New-ZbxHost -UseIP</c>, <c>New-ZbxTrigger -ManualClose</c>) from text, as
/// an <c>Import-Csv</c> row carries every column: <c>True</c>/<c>False</c>/<c>1</c>/<c>0</c> (any case, spaces around
/// ignored) bind as that value, and an empty cell is not given, so the field keeps its default and is not sent. PowerShell's
/// binder converts no text to a switch (its own refusal: "Boolean parameters accept only Boolean values and numbers"), so
/// without this a row's <c>False</c> bound nothing, silently, and an empty cell bound as present. A switch given bare
/// (<c>-ManualClose</c>) or as <c>-ManualClose:$false</c> passes through as it is.
/// </summary>
/// <remarks>
/// A transformation cannot leave a parameter unbound (a refusal is a binding error for the record, and the binder then
/// binds the cell as present), so an empty cell binds as <see langword="false"/> here, and the command's base unbinds it
/// before it reads the record (<see cref="ZabbixPipedRecord.DropEmptyCells"/>). Any other text is refused, the
/// record's binding error.
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixSwitchTextAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        if ((inputData is PSObject wrapped ? wrapped.BaseObject : inputData) is not string text) return inputData;
        return text.Trim().ToUpperInvariant() switch
        {
            "TRUE" or "1" => new SwitchParameter(true),
            "FALSE" or "0" => new SwitchParameter(false),
            // Bound as false, then unbound by the base (the remarks): not given.
            "" => new SwitchParameter(false),
            _ => throw new ArgumentTransformationMetadataException($"'{text}' is not a switch's value: give True, False, 1 or 0"),
        };
    }
}
