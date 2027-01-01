// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using Community.Zabbix.Tests.Conformance;

namespace Community.Zabbix.Tests;

/// <summary>
/// A fact the SDK hands out may gain a member, so its record is nominal: <c>required</c> <c>init</c> properties, no
/// positional constructor and no <c>Deconstruct</c>, which would break with each new member (ADR 0018 §3). A
/// <c>Deconstruct</c> stays only where the tuple is the point, and each is listed here with its reason.
/// </summary>
public sealed partial class DesignConformanceTests
{
    private static readonly Dictionary<string, string> DeconstructReasons = new(StringComparer.Ordinal)
    {
        ["ZabbixSample`1"] = "a sample is read as a pair: await foreach (var (time, value) in ...)",
        ["ZabbixSort`1"] = "a sort is a field and a direction, written and read as a pair",
        ["ZabbixStoreEntry`1"] = "a record struct that declared its Deconstruct before the nominal rule: sequence, time and record",
        ["ZabbixSendProgress"] = "a record struct that declared its Deconstruct before the nominal rule: outcome, count and time",
        ["ZabbixRequest"] = "a record struct that declared its Deconstruct before the nominal rule: payload and peer",
    };

    [Fact]
    public void Every_public_Deconstruct_is_listed_with_its_reason()
    {
        string[] declared = [.. Libraries.PublicTypes
            .Where(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Any(method => method.Name == "Deconstruct"))
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal)];

        Assert.Equal(DeconstructReasons.Keys.Order(StringComparer.Ordinal), declared);
        Assert.All(DeconstructReasons.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }

    [Theory]
    [InlineData(typeof(ZabbixApiMethodInfo))]
    [InlineData(typeof(ZabbixApiField))]
    public void The_catalogue_records_are_built_by_their_required_members(Type record)
    {
        // The only public constructor is the one an object initializer calls, and the compiler makes a caller set
        // every fact that has no absent value.
        Assert.All(record.GetConstructors(), constructor => Assert.Empty(constructor.GetParameters()));
        var nullability = new NullabilityInfoContext();
        string[] optional = [.. record.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is not null)
            .Where(property => !property.IsDefined(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute)))
            .Where(property => !property.PropertyType.IsGenericType || property.PropertyType.GetGenericTypeDefinition() != typeof(Nullable<>))
            .Where(property => nullability.Create(property).ReadState != NullabilityState.Nullable)
            .Select(property => property.Name)];

        Assert.Empty(optional);
    }
}
