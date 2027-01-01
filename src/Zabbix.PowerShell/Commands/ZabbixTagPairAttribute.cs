// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Binds a tag given as the shell has it — a hashtable of names to values, a <c>{tag, value}</c> hashtable, a read tag record, a
/// <c>[pscustomobject]</c> or hashtable with <c>Name</c>/<c>Value</c>, or the request record itself — to
/// <see cref="ZabbixTagRequest"/>; another record of the SDK's model (an event, a host) is no tag, whatever its <c>Name</c>. PowerShell binds no hashtable key by property name, so a hashtable
/// needs a parameter that takes it by value, and a conversion the shell gets wrong is a transformation attribute.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixTagPairAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject { BaseObject: not PSCustomObject } wrapped ? wrapped.BaseObject : inputData;
        if (input is null || ZabbixPipedRecord.IsEmptyCell(input)) return null;
        IEnumerable<object?> items = input is System.Collections.IEnumerable many and not string and not System.Collections.IDictionary ? many.Cast<object?>() : [input];
        return items.SelectMany(Pairs).ToArray();
    }

    // A hashtable with none of a tag's own keys names several tags at once: @{ env = 'prod'; role = 'web' }.
    private static IEnumerable<ZabbixTagRequest> Pairs(object? item)
    {
        if (ZabbixJsonBinder.Unwrap(item) is not System.Collections.IDictionary table || table.Keys.Cast<object>().Any(key => key.ToString() is { } name && (name.Equals("tag", StringComparison.OrdinalIgnoreCase) || name.Equals("name", StringComparison.OrdinalIgnoreCase)))) return [Pair(item)];
        return table.Cast<System.Collections.DictionaryEntry>().Select(entry => Build(entry.Key.ToString(), entry.Value is null ? null : LanguagePrimitives.ConvertTo<string>(entry.Value), item));
    }

    private static ZabbixTagRequest Pair(object? item)
    {
        object? value = item is PSObject { BaseObject: not PSCustomObject } wrapped ? wrapped.BaseObject : item;
        switch (value)
        {
            case ZabbixTagRequest request:
                return request;
            case System.Collections.IDictionary table:
                string? Key(string name) => table.Keys.Cast<object>().FirstOrDefault(k => string.Equals(k.ToString(), name, StringComparison.OrdinalIgnoreCase)) is { } key ? table[key]?.ToString() : null;
                return Build(Key("tag") ?? Key("name"), Key("value"), item);
            case not null when ZabbixPipedRecord.IsZabbixRecord(value) && value.GetType().GetProperty("Tag") is null:
                // A record of the SDK's model names its fields as Zabbix does: a tag record carries Tag, and an event's or a
                // host's Name is not a tag.
                throw new ArgumentTransformationMetadataException($"a {value.GetType().Name} is not a tag: give a tag record, or a {{tag, value}} (or {{Name, Value}}) object or hashtable");
            case not null:
                PSObject shell = PSObject.AsPSObject(item!);
                string? Property(string name) => shell.Properties[name]?.Value?.ToString();
                return Build(Property("Tag") ?? Property("Name"), Property("Value"), item);
            default:
                throw new ArgumentTransformationMetadataException("a tag is not null: give a {tag, value} (or {Name, Value}) object or hashtable");
        }
    }

    private static ZabbixTagRequest Build(string? tag, string? value, object? item)
        => string.IsNullOrWhiteSpace(tag)
            ? throw new ArgumentTransformationMetadataException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"'{item}' is not a tag: give an object or hashtable with a tag (or Name) and a value"))
            : new ZabbixTagRequest { Tag = tag, Value = value ?? string.Empty };
}
