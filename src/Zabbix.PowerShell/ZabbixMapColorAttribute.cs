// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// A map color (<c>font_color</c>, <c>line_color</c>, a link's <c>color</c>...): a <see cref="ZabbixNamedValues.MapColors"/>
/// name becomes its hex; six hex digits pass through as written; anything else is refused at binding, so the server
/// never sees a color the frontend would refuse (the frontend's own color rule, <c>CApiInputValidator</c>'s
/// <c>API_COLOR</c>: <c>/^[0-9a-f]{6}$/i</c>; the map API itself only checks the length).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixMapColorAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        if (ZabbixPipedRecord.IsEmptyCell(input)) return input;
        if (input is not string text) return input;
        return TryHex(text, out string? hex) ? hex : throw new ArgumentTransformationMetadataException(Refusal(text));
    }

    /// <summary>
    /// The six hex digits <paramref name="text"/> gives, as written or by a color's name. The one conversion of a color
    /// a user writes: a <c>-...Color</c> parameter and a color inside a hashtable-built record
    /// (<see cref="ZabbixJsonBinder"/>) both go through it.
    /// </summary>
    /// <param name="text">The text given.</param>
    /// <param name="hex">The color's six hex digits.</param>
    /// <returns><see langword="false"/> when the text is neither six hex digits nor a color's name.</returns>
    internal static bool TryHex(string text, [NotNullWhen(true)] out string? hex)
    {
        string trimmed = text.Trim();
        if (ZabbixNamedValues.MapColors.TryGetValue(trimmed, out hex)) return true;
        hex = trimmed.Length == 6 && trimmed.All(char.IsAsciiHexDigit) ? trimmed : null;
        return hex is not null;
    }

    /// <summary>What a text that is no color is refused with.</summary>
    /// <param name="text">The text given.</param>
    internal static string Refusal(string text) => string.Create(CultureInfo.InvariantCulture,
        $"'{text}' is not a color: give six hex digits (RRGGBB) or one of {string.Join(", ", ZabbixNamedValues.Names(ZabbixNamedValues.MapColors))}.");
}
