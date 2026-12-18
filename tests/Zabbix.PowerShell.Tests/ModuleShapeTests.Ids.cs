// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The libraries' typed-id rule (DesignConformanceTests.Every_public_id_an_object_owns_is_its_objects_id_type) over the
/// three module assemblies: every id parameter and output property is its object's id type (<c>-Id</c> on
/// <c>Get-ZbxHost</c> is a <see cref="ZabbixHostId"/>[], which a number, a decimal text or a piped record's typed id
/// binds), and a raw <see cref="ulong"/> id is one of the listed ones, whose object another parameter says.
/// </summary>
public sealed partial class ModuleShapeTests
{
    // Each names an object of any kind: an event's or alert's objectid (its kind is -Object or -Source), and a reference of
    // any entity.
    private static readonly HashSet<string> s_rawModuleIds =
    [
        "GetZbxAlertCommand.ObjectId: UInt64[]",
        "GetZbxEventCommand.ObjectId: UInt64[]",
        "GetZbxProblemCommand.ObjectId: UInt64[]",
        "ZabbixReference`1.Id: Nullable`1",
    ];

    [Fact]
    public void Every_module_id_an_object_owns_is_its_objects_id_type()
    {
        string[] offenders = [.. RawModuleIds().Where(offender => !s_rawModuleIds.Contains(offender))];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_listed_raw_module_id_is_still_a_raw_id()
        => Assert.Empty(s_rawModuleIds.Except(RawModuleIds()));

    private static IEnumerable<string> RawModuleIds()
    {
        foreach (Type type in ModuleUnderTest.All.SelectMany(module => module.Assembly.GetExportedTypes()))
        {
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (ModuleIdName().IsMatch(property.Name) && IsRawId(property.PropertyType)) yield return $"{type.Name}.{property.Name}: {property.PropertyType.Name}";
            }
        }
    }

    private static bool IsRawId(Type type)
    {
        Type element = Nullable.GetUnderlyingType(type) ?? type;
        return element == typeof(ulong) || (element.IsArray && IsRawId(element.GetElementType()!));
    }

    [GeneratedRegex("(^|[a-z0-9])(Id|Ids)$", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleIdName();
}
