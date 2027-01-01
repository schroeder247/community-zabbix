// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;

namespace Community.Zabbix.Tests;

/// <summary>What the reflection rules count as an id (docs/adr/0034-typed-ids.md): an object's id type, or a <see cref="ulong"/> where no object owns it.</summary>
internal static class IdTypes
{
    /// <summary>Whether <paramref name="type"/> is an id: a <see cref="ulong"/> or an <see cref="IZabbixId{TSelf}"/>.</summary>
    public static bool IsId(Type type)
        => type == typeof(ulong) || type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IZabbixId<>));

    /// <summary>The client's resource method for a typed id, when the resource has one.</summary>
    public static MethodInfo? ById(Type client)
        => client.GetMethods(BindingFlags.Public | BindingFlags.Instance).SingleOrDefault(method => method.Name == "ById" && method.GetParameters() is [{ ParameterType: var id }] && IsId(id));

    /// <summary>The id <paramref name="value"/> numbers, as <paramref name="type"/>: the number itself for a <see cref="ulong"/>.</summary>
    public static object Of(Type type, ulong value) => type == typeof(ulong) ? value : Activator.CreateInstance(type, value)!;
}
