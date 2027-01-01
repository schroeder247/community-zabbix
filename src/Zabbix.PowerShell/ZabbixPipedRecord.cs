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
            Unbind(cmdlet, property, key);
        }
    }

    /// <summary>
    /// Unbinds every parameter the piped record gave as an empty cell: an <c>Import-Csv</c> row carries every column, and an
    /// empty one is not given, so the field keeps its default, or its value on a <c>Set-</c>, and is not sent (a new item's
    /// interface is then its host's main one, as when the column is absent). The binder binds such a cell as present, with
    /// what the parameter's type makes of it: a <c>0</c> for a number, an empty length of time, nothing for a switch
    /// (<see cref="ZabbixSwitchTextAttribute"/>) and a reference. One it can't cast it leaves out itself
    /// (<see cref="IsEmptyCell"/>). A parameter that takes empty text as a value
    /// (<see cref="AllowEmptyStringAttribute"/>) keeps it. An empty text written on the command line is a value: it clears
    /// the field.
    /// </summary>
    /// <param name="cmdlet">The command.</param>
    /// <param name="piped">The piped record.</param>
    /// <param name="written">The parameters written on the command line, which the pipeline never rebinds.</param>
    public static void DropEmptyCells(PSCmdlet cmdlet, PSObject? piped, IReadOnlySet<string> written)
    {
        if (piped is null) return;
        // A record of the server is no row: an empty text it carries is its value, and only a null one it doesn't have.
        bool row = !IsZabbixRecord(piped.BaseObject);
        foreach (string key in cmdlet.MyInvocation.BoundParameters.Keys.ToArray())
        {
            if (written.Contains(key)) continue;
            PropertyInfo? property = cmdlet.GetType().GetProperty(key);
            if (property is null || property.GetCustomAttribute<AllowEmptyStringAttribute>() is not null) continue;
            if (Column(piped, property) is not { } column) continue;
            object? cell = column.Value is PSObject wrapped ? wrapped.BaseObject : column.Value;
            if (cell is null || (row && IsEmptyCell(cell))) Unbind(cmdlet, property, key);
        }
    }

    /// <summary>
    /// Carries a named value over by its name where the piped record's enum isn't the parameter's: the binder casts one
    /// enum to another by its number, and Zabbix numbers the same names differently from place to place (<c>0</c> is
    /// "equals" in a service's problem tags and "contains" in a <c>.get</c>).
    /// </summary>
    /// <param name="cmdlet">The command.</param>
    /// <param name="piped">The piped record.</param>
    /// <param name="written">The parameters written on the command line, which the pipeline never rebinds.</param>
    /// <returns>Why the record is refused: a name the parameter doesn't have; <see langword="null"/> when there is none.</returns>
    public static string? MatchNames(PSCmdlet cmdlet, PSObject? piped, IReadOnlySet<string> written)
    {
        if (piped is null) return null;
        foreach (PropertyInfo property in cmdlet.GetType().GetProperties())
        {
            Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (!type.IsEnum || written.Contains(property.Name)
                || !property.GetCustomAttributes<ParameterAttribute>().Any(use => use.ValueFromPipelineByPropertyName)
                || ZabbixJsonBinder.Unwrap(Column(piped, property)?.Value) is not Enum given || given.GetType() == type) continue;
            if (!Enum.TryParse(type, given.ToString(), out object? named))
                return $"-{property.Name} has no '{given}' here: use {string.Join(", ", Enum.GetNames(type))}";
            property.SetValue(cmdlet, named);
            cmdlet.MyInvocation.BoundParameters[property.Name] = named;
        }
        return null;
    }

    /// <summary>
    /// Whether a value is the text of an empty cell. A parameter's transformation hands it on as it is where its type has
    /// no empty value: the binder's own cast then fails, which is a binding error on the command line (<c>-Port ''</c>),
    /// while from the pipeline the binder passes over the property and the parameter stays not given. A transformation
    /// that refused it would refuse the whole row, whatever its other cells hold.
    /// </summary>
    /// <param name="value">The value, unwrapped.</param>
    internal static bool IsEmptyCell(object? value) => value is string text && string.IsNullOrWhiteSpace(text);

    // The piped record's property that binds a parameter by its name or an alias.
    private static PSPropertyInfo? Column(PSObject piped, PropertyInfo parameter)
        => new[] { parameter.Name }.Concat(parameter.GetCustomAttributes<AliasAttribute>(inherit: true).SelectMany(alias => alias.AliasNames))
            .Select(name => piped.Properties[name]).FirstOrDefault(found => found is not null);

    // Takes a parameter back to not given: its type's default, and out of the bound ones.
    private static void Unbind(PSCmdlet cmdlet, PropertyInfo property, string key)
    {
        property.SetValue(cmdlet, property.PropertyType.IsValueType && Nullable.GetUnderlyingType(property.PropertyType) is null ? Activator.CreateInstance(property.PropertyType) : null);
        cmdlet.MyInvocation.BoundParameters.Remove(key);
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
