// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Diagnostics;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Binds an OpenTelemetry id, 32 hexadecimal digits for a trace and 16 for a span, as the BCL's
/// <see cref="ActivityTraceId"/> or <see cref="ActivitySpanId"/>, which have no parser PowerShell's conversion finds. Text
/// that isn't one is the engine's <c>ParameterArgumentTransformationError</c>.
/// </summary>
/// <typeparam name="T"><see cref="ActivityTraceId"/> or <see cref="ActivitySpanId"/>.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixHexIdAttribute<T> : ArgumentTransformationAttribute
    where T : struct
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
        => Unwrapped(inputData) switch
        {
            null => null,
            string or T => new[] { Read(inputData) },
            IEnumerable many => many.Cast<object?>().Select(Read).ToArray(),
            _ => new[] { Read(inputData) },
        };

    private static object? Unwrapped(object? value) => value is PSObject wrapped ? wrapped.BaseObject : value;

    private static T Read(object? value)
    {
        if (Unwrapped(value) is T id) return id;
        // An id of digits alone is a number by the time it's here; its text is what was typed (about_Numeric_Literals).
        string text = LanguagePrimitives.ConvertTo<string>(value)?.Trim() ?? string.Empty;
        try
        {
            // By its bytes, which any case of the digits spells; the BCL's CreateFromString takes small letters alone.
            byte[] bytes = Convert.FromHexString(text);
            return typeof(T) == typeof(ActivityTraceId) ? (T)(object)ActivityTraceId.CreateFromBytes(bytes) : (T)(object)ActivitySpanId.CreateFromBytes(bytes);
        }
        catch (Exception failure) when (failure is FormatException or ArgumentOutOfRangeException)
        {
            throw new ArgumentTransformationMetadataException(typeof(T) == typeof(ActivityTraceId)
                ? $"'{text}' is not a trace id: 32 hexadecimal digits."
                : $"'{text}' is not a span id: 16 hexadecimal digits.", failure);
        }
    }
}
