// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Xml.Linq;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The libraries' record rule (DesignConformanceTests.Every_public_Deconstruct_is_listed_with_its_reason, ADR 0018 §3) over the
/// three module assemblies: a record a command writes may gain a member, so it has no positional constructor and no
/// <c>Deconstruct</c>, and its views name each column by property.
/// </summary>
public sealed partial class ModuleShapeTests
{
    private static Type[] ModuleRecords => [.. ModuleUnderTest.All
        .SelectMany(module => module.Assembly.GetExportedTypes())
        .Where(type => type.IsClass && type.GetMethod("<Clone>$") is not null)];

    [Fact]
    public void Every_record_the_modules_export_is_nominal()
    {
        string[] offenders = [.. ModuleRecords
            .SelectMany(type => new[]
            {
                type.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Any(constructor => constructor.GetParameters().Length > 0) ? $"{type.Name}: positional constructor" : null,
                type.GetMethod("Deconstruct", BindingFlags.Public | BindingFlags.Instance) is not null ? $"{type.Name}: Deconstruct" : null,
            })
            .OfType<string>()
            .Order(StringComparer.Ordinal)];

        Assert.NotEmpty(ModuleRecords);
        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_view_of_a_module_record_binds_its_columns_by_property()
    {
        Dictionary<string, Type> records = ModuleRecords.ToDictionary(type => type.FullName!, StringComparer.Ordinal);
        var offenders = new List<string>();
        int views = 0;
        foreach (string file in ModuleUnderTest.All.SelectMany(module => Directory.GetFiles(module.ProjectDirectory, "*.format.ps1xml")))
        {
            foreach (XElement view in XDocument.Load(file).Descendants("View"))
            {
                if (!records.TryGetValue(view.Element("ViewSelectedBy")?.Element("TypeName")?.Value ?? "", out Type? record)) continue;
                views++;
                offenders.AddRange(view.Descendants("ScriptBlock").Select(_ => $"{record.Name}: a column computed by a script block"));
                offenders.AddRange(view.Descendants("PropertyName")
                    .Where(property => record.GetProperty(property.Value, BindingFlags.Public | BindingFlags.Instance) is null)
                    .Select(property => $"{record.Name}: no property {property.Value}"));
            }
        }

        Assert.NotEqual(0, views);
        Assert.Empty(offenders);
    }
}
