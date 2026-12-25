// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Management.Automation;
using System.Reflection;
using System.Text.Json;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Binds what the shell writes for a condition on a tag to the parameter's own record: a tag filter
/// (<c>New-ZbxTagFilter</c>), a condition read back (a maintenance's <c>.Tags</c>), a tag (<c>New-ZbxTag</c>, a read
/// object's <c>.Tags</c>), a tag's name
/// (<c>-Tag env</c>), a hashtable of names to values (<c>-Tag @{ env = 'prod'; role = 'web' }</c>), or a hashtable or
/// object with the record's own fields.
/// </summary>
/// <remarks>
/// <para>
/// Zabbix has five records of a tag, an operator and a value, one per place they are used, whose operators differ in
/// number (<c>0</c> is "contains" in a <c>.get</c> and "equals" in a maintenance) and in which there are, and whose
/// default differs too. The shell has one meaning for all of them: a tag with a value is equal to it, a tag without one
/// exists, unless the operator says otherwise. The operator is carried over by its name, never by its number.
/// </para>
/// <para>
/// A record without <c>Exists</c> says it as "contains nothing in particular" (<c>Like</c> with an empty value), which
/// every value does.
/// </para>
/// </remarks>
/// <typeparam name="TRecord">The parameter's record: <see cref="ZabbixTagFilter"/>, or a request's own.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixTagConditionAttribute<TRecord> : ArgumentTransformationAttribute
    where TRecord : notnull
{
    private static readonly Type s_operator = typeof(TRecord).GetProperty("Operator", BindingFlags.Public | BindingFlags.Instance)!.PropertyType is { } type
        ? Nullable.GetUnderlyingType(type) ?? type
        : throw new InvalidOperationException();

    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = ZabbixJsonBinder.Unwrap(inputData);
        if (input is null || ZabbixPipedRecord.IsEmptyCell(input)) return null;
        IEnumerable<object?> items = input is IEnumerable many and not string and not IDictionary ? many.Cast<object?>() : [input];
        try
        {
            return items.SelectMany(Conditions).ToArray();
        }
        catch (Exception failure) when (failure is ArgumentException or JsonException or PSInvalidCastException)
        {
            throw new ArgumentTransformationMetadataException(failure.Message, failure);
        }
    }

    private static IEnumerable<TRecord> Conditions(object? item)
    {
        object? value = ZabbixJsonBinder.Unwrap(item);
        switch (value)
        {
            case TRecord record:
                return [record];
            case ZabbixTagFilter filter:
                return [Build(filter.Tag, filter.Operator?.ToString(), filter.Value)];
            case ZabbixTagRequest tag:
                return [Build(tag.Tag, null, tag.Value ?? string.Empty)];
            case ZabbixTag tag:
                return [Build(tag.Tag, null, tag.Value ?? string.Empty)];
            // a condition read back (a maintenance's or a map element's .Tags): each place's own record, by the names of its members
            case IZabbixAdditionalFields read when read.GetType() is var type && type.GetProperty("Tag") is not null && type.GetProperty("Operator") is not null:
                return [Read(name => type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)?.GetValue(read))];
            case string name when !string.IsNullOrWhiteSpace(name):
                return [Build(name, null, null)];
            case IDictionary table when Field(table, "tag") is null && Field(table, "name") is null:
                return table.Cast<DictionaryEntry>().Select(entry => Build(Convert.ToString(entry.Key, CultureInfo.InvariantCulture), null, Scalar(entry.Value)));
            case IDictionary table:
                return [Read(name => Field(table, name) is { } key ? table[key] : null)];
            case PSObject custom:
                return [Read(name => custom.Properties[name]?.Value)];
            default:
                throw Refuse(item);
        }

        TRecord Read(Func<string, object?> field) => Build(Scalar(field("tag") ?? field("name")), OperatorName(field("operator")), Scalar(field("value")));
    }

    private static TRecord Build(string? tag, string? operation, string? value)
    {
        if (string.IsNullOrWhiteSpace(tag)) throw new ArgumentException("a tag condition names a tag: give its name, a hashtable of names to values (@{ env = 'prod' }), or New-ZbxTagFilter's output");
        operation ??= value is null ? nameof(ZabbixTagOperator.Exists) : nameof(ZabbixTagOperator.Equal);
        if (operation == nameof(ZabbixTagOperator.Exists) && !Enum.IsDefined(s_operator, operation)) (operation, value) = (nameof(ZabbixTagOperator.Like), string.Empty);
        if (!Enum.TryParse(s_operator, operation, ignoreCase: true, out object? known) || !Enum.IsDefined(s_operator, known))
            throw new ArgumentException($"the condition on tag '{tag}' has no operator '{operation}' here: use {string.Join(", ", Enum.GetNames(s_operator))}");
        var table = new Hashtable(StringComparer.Ordinal) { ["tag"] = tag, ["operator"] = known };
        if (value is not null) table["value"] = value;
        return ZabbixJsonBinder.Bind(table, ZabbixContracts.Of<TRecord>());
    }

    // The operator as written: a member's name, or the number this record's field takes.
    private static string? OperatorName(object? given) => ZabbixJsonBinder.Unwrap(given) switch
    {
        null => null,
        Enum named => named.ToString(),
        { } other when Convert.ToString(other, CultureInfo.InvariantCulture) is { } text => Enum.TryParse(s_operator, text, ignoreCase: true, out object? known) ? known.ToString() : text,
        _ => null,
    };

    private static string? Scalar(object? value) => ZabbixJsonBinder.Unwrap(value) switch
    {
        null => null,
        string text => text,
        IEnumerable => throw new ArgumentException("a tag condition has one value: give New-ZbxTagFilter once for each"),
        { } other => Convert.ToString(other, CultureInfo.InvariantCulture),
    };

    private static object? Field(IDictionary table, string name) => table.Keys.Cast<object>().FirstOrDefault(key => string.Equals(key.ToString(), name, StringComparison.OrdinalIgnoreCase));

    private static ArgumentException Refuse(object? item)
        => new($"'{item}' is not a tag condition: give a tag's name, a hashtable of names to values (@{{ env = 'prod' }}), a tag, or New-ZbxTagFilter's output");
}
