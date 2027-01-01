// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Represents a reference to an API object: a parameter that points at an API object takes its id, its name, or the
/// object itself piped from a <c>Get-</c> cmdlet, and becomes an id before the call — one parameter, three spellings,
/// one resolution.
/// </summary>
/// <typeparam name="TEntity">The object referred to.</typeparam>
[System.ComponentModel.TypeConverter(typeof(ZabbixReferenceConverter))]
public sealed record ZabbixReference<TEntity>
{
    private ZabbixReference(ulong? id, string? name)
    {
        Id = id;
        Name = name;
    }

    /// <summary>The id, when it is known without asking the server.</summary>
    public ulong? Id { get; }

    /// <summary>The name, when the reference was written as one and the id is not yet known.</summary>
    public string? Name { get; }

    /// <summary>A reference by id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The reference.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "The reference's factories name the entity they reference, as ImmutableArray<T>.Empty names its element; the type argument is the point of the call.")]
    public static ZabbixReference<TEntity> ById(ulong id) => new(id, null);

    /// <summary>A reference by name; the server resolves it.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The reference, whose id is not known yet.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "The reference's factories name the entity they reference, as ImmutableArray<T>.Empty names its element; the type argument is the point of the call.")]
    public static ZabbixReference<TEntity> ByName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new ZabbixReference<TEntity>(null, name);
    }

    /// <summary>A reference to an object read from the server: its id, and its name for messages.</summary>
    /// <param name="entity">The object.</param>
    /// <returns>The reference, with the id.</returns>
    /// <exception cref="ArgumentException">The object carries no id (it was read with an <c>output</c> that left the id out).</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "The reference's factories name the entity they reference, as ImmutableArray<T>.Empty names its element; the type argument is the point of the call.")]
    public static ZabbixReference<TEntity> Of(TEntity entity) => Of(entity, ZabbixEntities.Of<TEntity>());

    // The reference to an object read by a shape: the entity's registered one, or the one a command reads its objects by
    // (ZabbixServerCmdlet.ShapeOf: a global macro's id is another member of the same record).
    private static ZabbixReference<TEntity> Of(TEntity entity, ZabbixEntityShape<TEntity> shape)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return shape.IdOf(entity) is { } id
            ? new ZabbixReference<TEntity>(id, shape.NameOf(entity))
            : throw new ArgumentException($"the {shape.Api} carries no {shape.IdField}: read it with an output that includes the id", nameof(entity));
    }

    /// <summary>
    /// Reads one argument as a reference: a reference as is, an object of <typeparamref name="TEntity"/>, a
    /// <see cref="ulong"/>, an integer, a decimal string (an id), or any other string (a name). A
    /// <see cref="PSObject"/> is unwrapped first.
    /// </summary>
    /// <param name="value">The argument.</param>
    /// <param name="reference">The reference.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> reads as a reference.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "The reference's factories name the entity they reference, as ImmutableArray<T>.Empty names its element; the type argument is the point of the call.")]
    public static bool TryFrom(object? value, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ZabbixReference<TEntity>? reference)
        => TryFrom(value, ZabbixEntities.TryGet(out ZabbixEntityShape<TEntity>? registered) ? registered : null, out reference);

    /// <summary>
    /// <see cref="TryFrom(object?, out ZabbixReference{TEntity}?)"/>, the object and a row's id read by <paramref name="shape"/>:
    /// the shape a command acts on its objects by (<see cref="ZabbixServerCmdlet.ShapeOf{TEntity}"/>).
    /// </summary>
    /// <param name="value">The value given.</param>
    /// <param name="shape">The shape that reads the id; <see langword="null"/> when the entity has none.</param>
    /// <param name="reference">The reference.</param>
    internal static bool TryFrom(object? value, ZabbixEntityShape<TEntity>? shape, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ZabbixReference<TEntity>? reference)
    {
        reference = (value is PSObject wrapped ? wrapped.BaseObject : value) switch
        {
            ZabbixReference<TEntity> given => given,
            TEntity entity when shape is not null && shape.IdOf(entity) is not null => Of(entity, shape),
            ulong id => ById(id),
            // a typed id is its number here, as the module's ids are (ZabbixPipedRecord drops what a foreign record binds)
            IZabbixId typed => ById(typed.Value),
            string text when ZabbixIdValues.TryParse(text, out ulong id) => ById(id),
            string { Length: > 0 } text when !string.IsNullOrWhiteSpace(text) => ByName(text),
            int number and >= 0 => ById((ulong)number),
            long number and >= 0 => ById((ulong)number),
            uint number => ById(number),
            // A record that carries the object's id by its own name (an Import-Csv row, a [pscustomobject]@{ HostId = 7 }):
            // the id binds as Get-'s -Id does by property name. Only such a record — a
            // typed object of another entity (an item carrying a HostId) stays refused, so a change never lands on an
            // object the pipeline did not name.
            PSCustomObject when value is PSObject record && IdOfRecord(record, shape) is { } id => ById(id),
            _ => null,
        };
        return reference is not null;
    }

    private static ulong? IdOfRecord(PSObject record, ZabbixEntityShape<TEntity>? shape)
    {
        if (shape is null) return null;
        // By the wire's name or the typed record's (usrgrpid or UserGroupId: what Get-'s -Id takes by property name as an
        // alias); PSObject's member lookup ignores case, so the wire's "hostid" also names a CSV's HostId column.
        object? id = (record.Properties[shape.IdField] ?? record.Properties[shape.IdMember])?.Value;
        id = id is PSObject wrapped ? wrapped.BaseObject : id;
        return id switch
        {
            ulong given => given,
            IZabbixId typed when typed.Value > 0 => typed.Value,
            string text when ZabbixIdValues.TryParse(text, out ulong parsed) => parsed,
            int number and > 0 => (ulong)number,
            long number and > 0 => (ulong)number,
            _ => null,
        };
    }

    /// <summary>
    /// The id as the wire's string, for a nested-record builder (<c>New-ZbxActionOperation -HostGroupIds</c>): a builder
    /// talks to no server, so a reference given by name has no id it could write, and is refused rather than dropped.
    /// </summary>
    /// <param name="parameter">The builder's parameter, for the message.</param>
    /// <exception cref="ArgumentException">The reference is a name.</exception>
    internal ulong RequireId(string parameter)
        => Id ?? throw new ArgumentException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"-{parameter} '{Name}': a nested-record builder resolves no names; give the {typeof(TEntity).Name[6..]}'s id, or the object itself (e.g. from Get-Zbx{typeof(TEntity).Name[6..]})."), parameter);

    /// <summary>The id, or the name in quotes.</summary>
    /// <returns>The id or the quoted name.</returns>
    public override string ToString() => Id?.ToString(CultureInfo.InvariantCulture) ?? $"'{Name}'";
}

/// <summary>
/// Binds any spelling of a reference — id, name, piped object, or a list of them — to
/// <see cref="ZabbixReference{TEntity}"/> or an array of it, at parameter binding. Nothing is resolved here: a name stays a name
/// until the cmdlet resolves every name of the call in one <c>.get</c> under its stop token.
/// </summary>
/// <typeparam name="TEntity">The object referred to.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixReferenceAttribute<TEntity> : ArgumentTransformationAttribute
{
    /// <summary>
    /// Whether the parameter takes ids and objects only (a nested-record builder's, which talks to no server and so
    /// resolves no name, or a reference to an object that has no name, such as a host interface): a name is then refused
    /// here, the parameter's binding error, not an error out of the command.
    /// </summary>
    public bool IdsOnly { get; set; }

    /// <summary>The column of a pipeline row for a parameter that accepts both a reference and a named property.</summary>
    public string? PipelineProperty { get; set; }

    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        // PowerShell tries the whole row before the individual property. Only the parameters that accept
        // both forms may read this column. An actual entity or a row carrying its id keeps its identity.
        if (PipelineProperty is { } column && inputData is PSObject { BaseObject: PSCustomObject } row
            && !ZabbixReference<TEntity>.TryFrom(row, out _) && row.Properties[column] is { } property)
            inputData = property.Value;
        return IdsOnly ? RefuseNames(TransformAny(NamedByParts(inputData))) : TransformAny(inputData);
    }

    // A part read from the server that names the object by its id (an action operation's user groups): that id. Only for a
    // parameter of a command that builds a part, which changes nothing: elsewhere a part carries its owner's id too (a web
    // scenario's step), and a change must land on nothing the caller did not name.
    private static object? NamedByParts(object? inputData)
    {
        if (ZabbixEntities.IdMemberOf(typeof(TEntity)) is not { } member) return inputData;
        object? input = ZabbixJsonBinder.Unwrap(inputData);
        return input is IEnumerable many and not string and not IDictionary ? many.Cast<object?>().Select(Id).ToArray() : Id(inputData);

        object? Id(object? item) => ZabbixJsonBinder.Unwrap(item) is { } part && ZabbixParts.IsPart(part.GetType()) && part.GetType().GetProperty(member)?.GetValue(part) is { } id ? id : item;
    }

    private static object? RefuseNames(object? transformed)
    {
        foreach (ZabbixReference<TEntity> reference in transformed switch { ZabbixReference<TEntity> one => [one], ZabbixReference<TEntity>[] many => many, _ => [] })
        {
            if (reference.Id is null)
            {
                string noun = typeof(TEntity).Name["Zabbix".Length..];
                throw new ArgumentTransformationMetadataException(string.Create(CultureInfo.InvariantCulture,
                    $"'{reference.Name}' is a name, and this parameter resolves no names: give the {noun}'s id, or the object itself (e.g. from Get-Zbx{noun})."));
            }
        }
        return transformed;
    }

    private static object? TransformAny(object? inputData)
    {
        // A [pscustomobject] stays wrapped: its members live on the PSObject (TryFrom reads the id from them).
        object? input = inputData is PSObject { BaseObject: not PSCustomObject } wrapped && wrapped.BaseObject is not TEntity ? wrapped.BaseObject : inputData;
        if (input is null) return null;
        // An empty cell (Import-Csv's "" for a column a row leaves blank) gives no reference, as an empty switch column is
        // not given (ZabbixPipedRecord.DropEmptyCells): the row is created without it rather than refused.
        if (input is string blank && string.IsNullOrWhiteSpace(blank)) return null;
        // Id 0 is Zabbix's "none" (a host's templateid/maintenanceid when it has none): never a reference. On
        // 8.0.0 a piped host binds its own TemplateId/MaintenanceId "0" by property name onto
        // Get-ZbxTrigger -Template/-Maintenance, and templateids: [0] empties the result. So a 0 is dropped, and a
        // parameter given only 0s is not bound at all.
        if (ZabbixReference<TEntity>.TryFrom(input, out ZabbixReference<TEntity>? single)) return IsNone(single) ? null : single;
        if (input is IEnumerable many and not string)
        {
            var references = new List<ZabbixReference<TEntity>>();
            bool any = false;
            foreach (object? item in many)
            {
                any = true;
                ZabbixReference<TEntity> reference = ZabbixReference<TEntity>.TryFrom(item, out ZabbixReference<TEntity>? parsed) ? parsed : throw Refuse(item);
                if (!IsNone(reference)) references.Add(reference);
            }
            // An empty list given is a list, and sent: Set-ZbxProxy -Host @() empties the proxy's hosts rather than
            // being dropped as unbound. Only a list of nothing but "none" ids is no reference at all.
            return references.Count == 0 && any ? null : references.ToArray();
        }
        throw Refuse(input);
    }

    private static bool IsNone(ZabbixReference<TEntity> reference) => reference.Id is 0;

    private static ArgumentTransformationMetadataException Refuse(object? value)
        => new(string.Create(CultureInfo.InvariantCulture,
            $"'{value}' ({value?.GetType().Name ?? "null"}) is not a reference to a {typeof(TEntity).Name}: give its id, its name, or the object itself."));
}
