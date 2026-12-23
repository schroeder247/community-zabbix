// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Management.Automation;
using System.Reflection;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Converts what <see cref="ZabbixReference{TEntity}.TryFrom(object?, out ZabbixReference{TEntity}?)"/> reads (an id, a name, the object, or a row carrying the
/// object's id) to a <see cref="ZabbixReference{TEntity}"/>, so <c>[Community.Zabbix.PowerShell.ZabbixReference[Community.Zabbix.ZabbixHost]]'web-01'</c>
/// casts, and a script function can declare the type a command's syntax shows and take a name.
/// </summary>
/// <remarks>
/// The reference's <see cref="System.ComponentModel.TypeConverterAttribute"/> names it, which PowerShell reads for every
/// closed form of the generic type. A command's own parameter keeps <c>ZabbixReferenceAttribute&lt;TEntity&gt;</c>,
/// which adds what is the parameter's policy rather than a conversion: id 0 dropped, a list, a name refused where only
/// ids will do. <c>ConvertTo</c> is not supported.
/// </remarks>
public sealed class ZabbixReferenceConverter : PSTypeConverter
{
    private static readonly ConcurrentDictionary<Type, MethodInfo?> s_tryFrom = new();

    /// <inheritdoc/>
    public override bool CanConvertFrom(object sourceValue, Type destinationType) => sourceValue is not null && TryFromOf(destinationType) is not null;

    /// <inheritdoc/>
    public override object? ConvertFrom(object sourceValue, Type destinationType, IFormatProvider formatProvider, bool ignoreCase)
    {
        ArgumentNullException.ThrowIfNull(destinationType);
        MethodInfo tryFrom = TryFromOf(destinationType) ?? throw new PSInvalidCastException($"'{destinationType}' is not a Zabbix reference");
        object?[] arguments = [sourceValue, null];
        return (bool)tryFrom.Invoke(null, arguments)!
            ? arguments[1]
            : throw new PSInvalidCastException($"'{sourceValue}' is not a reference to a {destinationType.GetGenericArguments()[0].Name}: give its id, its name, or the object itself.");
    }

    /// <inheritdoc/>
    public override bool CanConvertTo(object sourceValue, Type destinationType) => false;

    /// <inheritdoc/>
    public override object ConvertTo(object sourceValue, Type destinationType, IFormatProvider formatProvider, bool ignoreCase)
        => throw new NotSupportedException("a Zabbix reference converts to nothing");

    // ZabbixReference<TEntity>.TryFrom of the closed type, looked up once per entity.
    private static MethodInfo? TryFromOf(Type? destinationType)
        => destinationType is { IsGenericType: true } && destinationType.GetGenericTypeDefinition() == typeof(ZabbixReference<>)
            ? s_tryFrom.GetOrAdd(destinationType, static type => type.GetMethod(nameof(ZabbixReference<object>.TryFrom), BindingFlags.Public | BindingFlags.Static))
            : null;
}
