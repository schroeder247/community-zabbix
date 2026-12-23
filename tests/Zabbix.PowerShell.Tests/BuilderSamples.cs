// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>A value for each parameter of the builders, so a test can give a command every one it has.</summary>
internal static class BuilderSamples
{
    /// <summary>A value for <paramref name="parameter"/>.</summary>
    /// <param name="parameter">A builder's parameter.</param>
    public static object? Of(PropertyInfo parameter)
        // A secret of a builder is a user macro's name (ZabbixSecretMacro).
        => parameter.IsDefined(typeof(ZabbixSecretMacroAttribute)) ? "{$SECRET}" : Sample(parameter.PropertyType);

    // A value for one builder parameter: "AABBCC" for a string passes the color check and stays itself as a widget type;
    // the SDK's value for a parameter of one of Zabbix's grammars; an enum's second
    // member (non-zero where there is one); a nested record built from its own contract.
    private static object? Sample(Type type)
    {
        Type bare = Nullable.GetUnderlyingType(type) ?? type;
        if (bare == typeof(ZabbixDuration) || bare == typeof(ZabbixInterval)) return bare.GetMethod("Parse", [typeof(string)])!.Invoke(null, ["1h"]);
        if (bare == typeof(ZabbixPort)) return ZabbixPort.Parse("80");
        if (bare == typeof(ZabbixColor)) return ZabbixColor.Parse("AABBCC");
        if (bare == typeof(ZabbixMacroName)) return ZabbixMacroName.Parse("AABBCC");
        if (bare == typeof(ZabbixLldMacroName)) return ZabbixLldMacroName.Parse("AABBCC");
        if (bare == typeof(ZabbixItemKey)) return ZabbixItemKey.Parse("app.status");
        if (bare == typeof(ZabbixPeer[])) return new[] { ZabbixPeer.Parse("192.0.2.1") };
        if (bare == typeof(string)) return "AABBCC";
        if (bare == typeof(int) || bare == typeof(long) || bare == typeof(ulong) || bare == typeof(double)) return 3;
        if (bare == typeof(bool)) return true;
        if (bare == typeof(System.Management.Automation.SwitchParameter)) return new System.Management.Automation.SwitchParameter(true);
        if (bare == typeof(ulong)) return "5";
        if (bare.IsValueType && typeof(IZabbixId).IsAssignableFrom(bare)) return Activator.CreateInstance(bare, 5UL);   // a typed id: -GroupId 5
        if (bare.IsGenericType && bare.GetGenericTypeDefinition() == typeof(ZabbixReference<>)) return "5";
        if (bare == typeof(DateOnly)) return new DateOnly(2027, 1, 2);
        if (bare == typeof(TimeOnly)) return new TimeOnly(2, 0);
        if (bare == typeof(TimeSpan)) return TimeSpan.FromSeconds(30);   // a number of seconds on the wire: -DisplayPeriod 30
        if (bare == typeof(DateTimeOffset)) return DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        if (bare == typeof(ZabbixTimePeriod)) return ZabbixTimePeriod.Parse("1-5,09:00-18:00");
        if (bare == typeof(JsonElement)) return JsonElement.Parse("\"a=b\"");
        if (bare.IsEnum)
        {
            Array values = Enum.GetValues(bare);
            return values.GetValue(values.Length > 1 ? 1 : 0);
        }
        if (bare == typeof(string[])) return new[] { "5" };
        if (bare.IsArray)
        {
            Type element = bare.GetElementType()!;
            if (element.IsGenericType && element.GetGenericTypeDefinition() == typeof(ZabbixReference<>)) return new[] { "5" };
            Array array = Array.CreateInstance(element, 1);
            array.SetValue(element.IsValueType ? Sample(element) : SampleRecord(element, 0), 0);
            return array;
        }
        return SampleRecord(bare, 0);
    }

    private static object SampleRecord(Type type, int depth)
    {
        JsonTypeInfo info = global::Community.Zabbix.ZabbixApiJson.Default.GetTypeInfo(type)!;
        return JsonSerializer.Deserialize(SampleJson(info, depth).ToJsonString(), info)!;
    }

    private static JsonObject SampleJson(JsonTypeInfo info, int depth)
    {
        var sample = new JsonObject();
        foreach (JsonPropertyInfo property in info.Properties)
            if (SampleNode(property.PropertyType, depth) is { } node) sample[property.Name] = node;
        return sample;
    }

    private static JsonNode? SampleNode(Type type, int depth)
    {
        Type bare = Nullable.GetUnderlyingType(type) ?? type;
        if (bare == typeof(string) || bare == typeof(ulong) || typeof(IZabbixId).IsAssignableFrom(bare)) return JsonValue.Create("1");
        if (bare == typeof(int) || bare == typeof(long) || bare == typeof(ulong) || bare == typeof(double)) return JsonValue.Create(1);
        if (bare == typeof(bool)) return JsonValue.Create(true);
        if (bare.IsEnum) return JsonValue.Create(Convert.ToInt64(Enum.GetValues(bare).GetValue(0), System.Globalization.CultureInfo.InvariantCulture));
        // A value of one of Zabbix's grammars is text on the wire.
        if (bare.IsValueType && bare.Namespace == "Community.Zabbix" && global::Community.Zabbix.ZabbixApiJson.Default.GetTypeInfo(bare) is { Kind: JsonTypeInfoKind.None } grammar)
            return JsonSerializer.SerializeToNode(Sample(bare), grammar);
        if (depth > 2) return null;
        if (bare.IsGenericType && bare.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
            return SampleNode(bare.GetGenericArguments()[0], depth + 1) is { } item ? new JsonArray(item) : null;
        return bare.Namespace is "Community.Zabbix" or "Community.Zabbix.Requests" && global::Community.Zabbix.ZabbixApiJson.Default.GetTypeInfo(bare) is { Kind: JsonTypeInfoKind.Object } nested
            ? SampleJson(nested, depth + 1)
            : null;
    }
}
