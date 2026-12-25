// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// A date (<c>-ActiveSince</c>, <c>-ActiveTill</c> on a report), every one a <see cref="DateOnly"/>: a string is a date in
/// the invariant culture (<c>yyyy-MM-dd</c>), a date and time (<c>Get-Date</c>'s <see cref="DateTime"/>, or a
/// <see cref="DateTimeOffset"/>) is its own day, and a <see cref="DateOnly"/> passes through. Every <see cref="DateOnly"/>
/// parameter of the modules carries it (<c>ParameterShapeTests</c>). A binary cmdlet's binding converts text with the
/// session's culture (about_Type_Conversion), so without the attribute a day and a month written with slashes are read
/// month first on an American workstation and day first on a German one; with it the text reads as every other date and
/// time of the modules does (<see cref="ZabbixClockAttribute"/>), in the invariant culture.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixDateAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        if (ZabbixPipedRecord.IsEmptyCell(input)) return input;
        return input switch
        {
            null or DateOnly => input,
            DateTime time => DateOnly.FromDateTime(time),
            DateTimeOffset time => DateOnly.FromDateTime(time.DateTime),
            string text when DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateOnly date) => date,
            _ => throw new ArgumentTransformationMetadataException($"'{input}' is not a date: give yyyy-MM-dd text or a date (Get-Date)."),
        };
    }
}
