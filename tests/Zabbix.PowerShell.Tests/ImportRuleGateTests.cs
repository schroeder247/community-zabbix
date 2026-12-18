// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using Community.Zabbix.PowerShell.Commands;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// <c>Import-ZbxConfiguration</c> asks its second question when a rule deletes what the document does not name: read from
/// the typed rule records, never from the text a serializer writes, so every family that can delete is held to it.
/// </summary>
public sealed class ImportRuleGateTests
{
    public static TheoryData<string> DeletingFamilies => [.. typeof(ZabbixConfigurationImportRuleRequest).GetProperties()
        .Where(family => family.PropertyType.GetProperty("DeleteMissing") is not null)
        .Select(family => family.Name)];

    [Theory]
    [MemberData(nameof(DeletingFamilies))]
    public void Every_rule_family_that_can_delete_raises_the_second_question(string family)
    {
        Assert.True(ImportZbxConfigurationCommand.DeletesMissing(Rules(family, deleteMissing: true)));
        Assert.False(ImportZbxConfigurationCommand.DeletesMissing(Rules(family, deleteMissing: false)));
    }

    [Fact]
    public void Rules_that_delete_nothing_raise_no_second_question()
        => Assert.False(ImportZbxConfigurationCommand.DeletesMissing(new ZabbixConfigurationImportRuleRequest()));

    // Rules with one family, whose deleteMissing is given, set through the records' own init accessors.
    private static ZabbixConfigurationImportRuleRequest Rules(string family, bool deleteMissing)
    {
        PropertyInfo property = typeof(ZabbixConfigurationImportRuleRequest).GetProperty(family)!;
        object rule = Activator.CreateInstance(property.PropertyType)!;
        property.PropertyType.GetProperty("DeleteMissing")!.SetValue(rule, deleteMissing);
        var rules = new ZabbixConfigurationImportRuleRequest();
        property.SetValue(rules, rule);
        return rules;
    }
}
