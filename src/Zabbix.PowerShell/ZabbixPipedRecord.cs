// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The rule a generated <c>New-</c> or <c>Set-</c> applies to what a piped record bound by property name. The binder
/// matches a property by its name alone, and the same name means different things on different records: an event's
/// <c>Name</c> is not a host's name, an item's <c>HostId</c> is not the host a new item is created on, a template's
/// <c>Groups</c> are template groups. So a piped Zabbix record (a read record, or any record of the SDK's model) keeps
/// only what is its own: a reference to its own object (<c>-Template</c> from a template) and a parameter that names the
/// record's own id (<c>-HostId</c> from a host, <c>-TemplateId</c> from a template). Every other property it bound is
/// unbound. A record that is not a Zabbix record (an <c>Import-Csv</c> row, a <c>[pscustomobject]</c>) names its
/// columns as the user wrote them, and binds them all.
/// </summary>
internal static class ZabbixPipedRecord
{
    /// <summary>The engine's own id for a piped object that binds no parameter, which a command that takes every piped object writes for it.</summary>
    internal const string EngineInputNotBound = "InputObjectNotBound";

    /// <summary>Whether <paramref name="value"/> is a record of the SDK's model, whose property names are Zabbix's fields.</summary>
    /// <param name="value">The piped object, unwrapped.</param>
    public static bool IsZabbixRecord(object? value)
        => value is not null && (ZabbixEntities.IsEntity(value.GetType()) || value.GetType().Assembly == typeof(ZabbixHost).Assembly);

    /// <summary>
    /// Unbinds every parameter a piped record of <paramref name="record"/> bound by property name that is not its own
    /// (the class's rule): its value is cleared and it leaves <c>MyInvocation.BoundParameters</c>, so a required-field
    /// check sees it as not given.
    /// </summary>
    /// <param name="cmdlet">The command.</param>
    /// <param name="record">The piped record's type.</param>
    /// <param name="written">The parameters written on the command line, which the pipeline never rebinds.</param>
    /// <param name="exempt">The parameter the pipeline binds by value (the command's own hidden <c>-InputObject</c>).</param>
    public static void DropForeign(PSCmdlet cmdlet, Type record, IReadOnlySet<string> written, string exempt)
    {
        string? own = ZabbixEntities.IdMemberOf(record);
        foreach (string key in cmdlet.MyInvocation.BoundParameters.Keys.ToArray())
        {
            if (key == exempt || written.Contains(key)) continue;
            PropertyInfo? property = cmdlet.GetType().GetProperty(key);
            if (property is null || Owns(property, record, own)) continue;
            property.SetValue(cmdlet, property.PropertyType.IsValueType && Nullable.GetUnderlyingType(property.PropertyType) is null ? Activator.CreateInstance(property.PropertyType) : null);
            cmdlet.MyInvocation.BoundParameters.Remove(key);
        }
    }

    /// <summary>
    /// Unbinds every switch and every reference the piped record gave as an empty cell (<see cref="ZabbixSwitchTextAttribute"/>
    /// binds empty text as <see langword="false"/>, a reference transformation binds it as no reference, and the binder
    /// binds a <see langword="null"/> cell, a row's last empty field, as present): an <c>Import-Csv</c> row carries every
    /// column, and an empty one is not given, so the field keeps its default and is not sent (a new item's interface is
    /// then its host's main one, as when the column is absent).
    /// </summary>
    /// <param name="cmdlet">The command.</param>
    /// <param name="piped">The piped record.</param>
    /// <param name="written">The parameters written on the command line, which the pipeline never rebinds.</param>
    public static void DropEmptyCells(PSCmdlet cmdlet, PSObject? piped, IReadOnlySet<string> written)
    {
        if (piped is null) return;
        foreach (string key in cmdlet.MyInvocation.BoundParameters.Keys.ToArray())
        {
            if (written.Contains(key)) continue;
            PropertyInfo? property = cmdlet.GetType().GetProperty(key);
            bool isSwitch = property?.GetCustomAttribute<ZabbixSwitchTextAttribute>() is not null;
            bool isReference = property?.GetCustomAttributes().Any(attribute => attribute.GetType() is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(ZabbixReferenceAttribute<>)) == true;
            if (property is null || (!isSwitch && !isReference)) continue;
            PSPropertyInfo? column = new[] { key }.Concat(property.GetCustomAttributes<AliasAttribute>(inherit: true).SelectMany(alias => alias.AliasNames))
                .Select(name => piped.Properties[name]).FirstOrDefault(found => found is not null);
            if (column is null) continue;
            object? cell = column.Value is PSObject wrapped ? wrapped.BaseObject : column.Value;
            if (cell is not null && (cell is not string text || !string.IsNullOrWhiteSpace(text))) continue;
            property.SetValue(cmdlet, isSwitch ? default(SwitchParameter) : null);
            cmdlet.MyInvocation.BoundParameters.Remove(key);
        }
    }

    /// <summary>
    /// Forgets what the record just processed bound from the pipeline: removes every key of
    /// <c>MyInvocation.BoundParameters</c> that is not in <paramref name="written"/>. Before it binds the next record,
    /// the engine resets each parameter a record bound by property name to its default, but leaves its key in that
    /// dictionary, so a record that binds nothing would read as if it had bound what an earlier record did (measured on
    /// PowerShell 7.6). With the keys forgotten after each record, the next record's binding adds back exactly the keys it
    /// binds, and each record's keys are its own. Call it at the end of every <c>ProcessRecord</c> of a command that
    /// reads the dictionary per record.
    /// </summary>
    /// <param name="cmdlet">The command.</param>
    /// <param name="written">The parameters written on the command line, read in <c>BeginProcessing</c>.</param>
    public static void Forget(PSCmdlet cmdlet, IReadOnlySet<string> written)
    {
        foreach (string key in cmdlet.MyInvocation.BoundParameters.Keys.ToArray())
            if (!written.Contains(key)) cmdlet.MyInvocation.BoundParameters.Remove(key);
    }

    /// <summary>
    /// Whether the piped record bound something besides <paramref name="exempt"/> and what was written: a piped object
    /// that binds nothing is refused as the binder refuses one (<c>InputObjectNotBound</c>).
    /// </summary>
    /// <param name="cmdlet">The command.</param>
    /// <param name="written">The parameters written on the command line.</param>
    /// <param name="exempt">The by-value parameter.</param>
    public static bool BoundAny(PSCmdlet cmdlet, IReadOnlySet<string> written, string exempt)
        => cmdlet.MyInvocation.BoundParameters.Keys.Any(key => key != exempt && !written.Contains(key));

    /// <summary>Why a piped object bound nothing, for the refusal's message.</summary>
    /// <param name="piped">The piped object, unwrapped.</param>
    public static string WhyUnbound(object piped) => piped switch
    {
        System.Collections.IDictionary => "a hashtable's keys are not properties: pipe [pscustomobject]$hashtable instead",
        _ when IsZabbixRecord(piped) => $"a {piped.GetType().Name} carries nothing of its own that the command takes",
        _ => "no property of it names a parameter of the command",
    };

    private static bool Owns(PropertyInfo property, Type record, string? own)
    {
        Type type = property.PropertyType.IsArray ? property.PropertyType.GetElementType()! : property.PropertyType;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ZabbixReference<>)) return type.GetGenericArguments()[0] == record;
        if (own is null) return false;
        return string.Equals(property.Name, own, StringComparison.OrdinalIgnoreCase)
            || property.GetCustomAttributes<AliasAttribute>(inherit: true).SelectMany(alias => alias.AliasNames).Contains(own, StringComparer.OrdinalIgnoreCase);
    }
}
