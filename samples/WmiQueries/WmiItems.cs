// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Community.Zabbix;

namespace WmiQueries;

/// <summary>
/// WMI's classes through the named queries of <c>queries.json</c>: a query's rows as JSON for
/// dependent items, or as discovery rows. It's portable: <see cref="WmiReader"/> runs a query on
/// Windows, and the tests give it rows of their own.
/// </summary>
/// <param name="settings">The queries.</param>
/// <param name="read">Runs a query and returns its rows; it may block, as System.Management
/// does.</param>
internal sealed class WmiItems(
    WmiSettings settings,
    Func<WmiQuery, IReadOnlyList<WmiRow>> read) : ZabbixItemProvider
{
    /// <inheritdoc/>
    public override IReadOnlyList<ZabbixItemDefinition> Items { get; } =
    [
        new(
            "win.wmi.get",
            "A named query's rows as a JSON array of objects, each property to its value.")
        {
            TestKey = "win.wmi.get[os]"
        },
        new(
            "win.wmi.discovery",
            "A named query's rows as discovery rows, one macro per property: {#CAPTION} for Caption.")
        {
            TestKey = "win.wmi.discovery[os]"
        },
    ];

    /// <inheritdoc/>
    public override async ValueTask<ZabbixAgentAnswer> GetValueAsync(
        ZabbixItemKey key,
        CancellationToken cancellationToken = default)
    {
        if (key.Parameters.Count != 1)
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                "The key takes the name of a query in queries.json: win.wmi.get[os].");
        }
        if (!settings.Queries.TryGetValue(key[0], out WmiQuery? query))
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                $"No query is named {key[0]}. queries.json names {string.Join(", ", settings.Queries.Keys.Order(StringComparer.Ordinal))}.");
        }

        // The read blocks a pool thread for at most the settings' timeout; the check's deadline
        // ends only this wait.
        IReadOnlyList<WmiRow> rows = await Task.Run(() => read(query), cancellationToken)
            .WaitAsync(cancellationToken);
        return ZabbixAgentAnswer.Supported(
            key,
            key.Name == "win.wmi.discovery" ? Discovery(rows) : Json(rows));
    }

    /// <summary>
    /// The macro for a property: its name in upper case, <c>{#COMMANDLINE}</c> for CommandLine.
    /// </summary>
    public static string Macro(string property)
        => "{#"
            + string.Concat(
                property.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_'))
            + "}";

    private static string Discovery(IReadOnlyList<WmiRow> rows)
        => ZabbixDiscovery.Create(
            rows,
            row => row.Properties
                .Select(property =>
                    ((ZabbixLldMacroName)Macro(property.Name), (string?)Text(property.Value))))
            .ToString();

    private static string Json(IReadOnlyList<WmiRow> rows)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartArray();
            foreach (WmiRow row in rows)
            {
                json.WriteStartObject();
                foreach (WmiProperty property in row.Properties)
                {
                    json.WritePropertyName(property.Name);
                    Write(json, property.Value);
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    // WMI's types as JSON's: numbers as numbers, Booleans as Booleans, arrays as arrays, the rest
    // (dates included, which WMI gives as CIM text) as strings.
    private static void Write(Utf8JsonWriter json, object? value)
    {
        switch (value)
        {
            case null:
                json.WriteNullValue();
                break;
            case bool flag:
                json.WriteBooleanValue(flag);
                break;
            case byte or sbyte or short or ushort or int or uint or long:
                json.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                break;
            case ulong number:
                json.WriteNumberValue(number);
                break;
            case float or double
                when double.IsFinite(Convert.ToDouble(value, CultureInfo.InvariantCulture)):
                json.WriteNumberValue(Convert.ToDouble(value, CultureInfo.InvariantCulture));
                break;
            case Array items:
                json.WriteStartArray();
                foreach (object? item in items)
                    Write(json, item);
                json.WriteEndArray();
                break;
            default:
                json.WriteStringValue(Text(value));
                break;
        }
    }

    // A value as a macro's text: an array's items joined with commas.
    private static string Text(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        Array items => string.Join(",", items.Cast<object?>().Select(Text)),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };
}
