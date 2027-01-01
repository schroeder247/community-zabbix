// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// A web scenario step's <c>-Posts</c>, which Zabbix takes as raw text or as a list of form fields
/// (<c>API_HTTP_POST</c>). The argument's own shape says which, and no key's spelling changes it:
/// <list type="bullet">
/// <item>Text is the request body, sent as it is written and never read as JSON (<c>'user=Admin&amp;password=zabbix'</c>, <c>'{"a":1}'</c>).</item>
/// <item>A hashtable is names to values, one form field per key, whatever the keys are called
/// (<c>@{ user = 'Admin'; password = 'zabbix' }</c>, an <c>[ordered]</c> one in its order; <c>@{ name = 'Admin' }</c> is the field <c>name</c>).</item>
/// <item>A list is the fields as Zabbix names them, each element one <c>@{ name = ...; value = ... }</c> or an object with
/// those properties: the form for a field name that repeats, and what a step read from the server holds
/// (<c>@(@{ name = 'user'; value = 'Admin' })</c> for one field).</item>
/// </list>
/// A <see cref="JsonElement"/> passes through.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixHttpPostsAttribute : ArgumentTransformationAttribute
{
    private const string Name = "name";
    private const string Value = "value";

    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = Unwrap(inputData);
        switch (input)
        {
            case null:
                return null;
            case JsonElement element:
                return element.Clone();
            case string text:
                return ZabbixJsonShape.FromValue(text);
        }
        var fields = new List<object?>();
        if (input is IDictionary named)
        {
            // Names to values: one field per key, its value as the text a form sends.
            foreach (DictionaryEntry entry in named)
                fields.Add(new OrderedDictionary { [Name] = Text(entry.Key), [Value] = Text(Unwrap(entry.Value)) });
        }
        else
        {
            // A list's elements, or the one object given alone, are fields as Zabbix names them.
            foreach (object? given in input is IEnumerable many ? many.Cast<object?>() : [input])
            {
                object? item = Unwrap(given);
                if (item is IDictionary table ? !IsField(table) : item is not PSObject { BaseObject: PSCustomObject })
                {
                    throw new ArgumentTransformationMetadataException(string.Create(CultureInfo.InvariantCulture,
                        $"'{Shown(item)}' ({item?.GetType().Name ?? "null"}) is not a form field: give the raw body as text, the form fields as one hashtable of names to values, or a list in which each element is one field, @{{ name = ...; value = ... }}."));
                }
                fields.Add(item);
            }
        }
        try
        {
            return ZabbixJsonShape.FromValue(fields.ToArray());
        }
        catch (ArgumentException refused)
        {
            throw new ArgumentTransformationMetadataException(refused.Message, refused);
        }
    }

    // A hashtable in a message, by its keys: its own text is its type's name.
    private static string Shown(object? item)
        => item is IDictionary table ? "@{ " + string.Join("; ", table.Keys.Cast<object?>().Select(Text)) + " }" : Text(item);

    private static object? Unwrap(object? value) => value is PSObject { BaseObject: not PSCustomObject } wrapped ? wrapped.BaseObject : value;

    // A field as Zabbix names it: a name, and nothing but a name and a value.
    private static bool IsField(IDictionary table)
    {
        bool named = false;
        foreach (object key in table.Keys)
        {
            string text = Text(key);
            if (string.Equals(text, Name, StringComparison.OrdinalIgnoreCase)) named = true;
            else if (!string.Equals(text, Value, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return named;
    }

    private static string Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
}
