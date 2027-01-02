// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;

namespace Community.Zabbix;

/// <summary>
/// Represents one object of an API client, by its id, <c>zabbix.Items.ById(id)</c>, or by the name that is unique to it,
/// <c>zabbix.Templates.ByName("Linux by Zabbix agent")</c>: the same resource either way. No call is made until it's asked.
/// </summary>
/// <typeparam name="T">The record the API reads the object as.</typeparam>
/// <typeparam name="TId">The object's id type (docs/adr/0034-typed-ids.md).</typeparam>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public class ZabbixObjectResource<T, TId>
    where T : class
    where TId : struct, IZabbixId<TId>
{
    private string DebuggerDisplay => Id is { } id ? $"{typeof(T).Name} {id}" : $"{typeof(T).Name} {Name ?? "(any)"}";

    private readonly string? _objectType;
    private readonly Func<TId, CancellationToken, Task<T?>>? _find;
    private readonly Func<string, CancellationToken, Task<T?>>? _findByName;
    private readonly Func<T, TId?>? _idOf;

    /// <summary>Initializes a resource for mocking; every member of a resource built this way is to be overridden.</summary>
    protected ZabbixObjectResource()
    {
    }

    internal ZabbixObjectResource(TId id, string objectType, Func<TId, CancellationToken, Task<T?>> find)
    {
        Id = id;
        _objectType = objectType;
        _find = find;
    }

    internal ZabbixObjectResource(string name, string objectType, Func<TId, CancellationToken, Task<T?>> find, Func<string, CancellationToken, Task<T?>> findByName, Func<T, TId?> idOf)
    {
        Name = name;
        _objectType = objectType;
        _find = find;
        _findByName = findByName;
        _idOf = idOf;
    }

    /// <summary>
    /// Gets the id the resource was reached by; <see langword="null"/> for a resource reached by name, which stays so after a read
    /// (the record a read returns carries the id).
    /// </summary>
    public virtual TId? Id { get; }

    /// <summary>Gets the object's name, when the resource was reached by it; <see langword="null"/> when it was reached by id.</summary>
    public virtual string? Name { get; }

    /// <summary>Reads the object.</summary>
    /// <param name="cancellationToken">A token that cancels the call.</param>
    /// <returns>The object, as the API reads it.</returns>
    /// <exception cref="ZabbixNotFoundException">The server has no object with this id or name that the caller may read.</exception>
    public virtual async Task<T> GetAsync(CancellationToken cancellationToken = default)
        => await FindAsync(cancellationToken).ConfigureAwait(false) ?? throw NotFound();

    /// <summary>
    /// Whether the object exists on the server: the Tester-Doer beside <see cref="GetAsync"/>, which throws
    /// <see cref="ZabbixNotFoundException"/> where this answers <see langword="false"/>.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the call.</param>
    /// <returns><see langword="true"/> when the server has an object with this id or name that the caller may read.</returns>
    public virtual async Task<bool> ExistsAsync(CancellationToken cancellationToken = default)
        => await FindAsync(cancellationToken).ConfigureAwait(false) is not null;

    /// <summary>Reads the object, if there is one: by its id, or reached by name, in one read filtered by the name.</summary>
    /// <param name="cancellationToken">A token that cancels the call.</param>
    /// <returns>The object, or <see langword="null"/> when the server has none with this id or name that the caller may read.</returns>
    public virtual Task<T?> FindAsync(CancellationToken cancellationToken = default)
    {
        if (Id is { } id) return (_find ?? throw Mocked())(id, cancellationToken);
        return (_findByName ?? throw Mocked())(Name ?? throw Mocked(), cancellationToken);
    }

    /// <summary>
    /// The object's id: the resource's own, or, for a resource reached by name, read in one call filtered by the name, so a change
    /// or a delete names the object as the API requires.
    /// </summary>
    internal async Task<TId> IdAsync(CancellationToken cancellationToken)
    {
        if (Id is { } id) return id;
        T found = await FindAsync(cancellationToken).ConfigureAwait(false) ?? throw NotFound();
        return (_idOf ?? throw Mocked())(found)
            ?? throw new InvalidDataException($"The server answered the read of {_objectType} '{Name}' without its id.");
    }

    private ZabbixNotFoundException NotFound()
        => Id is { } id ? ZabbixNotFoundException.ForId(_objectType ?? "object", id.Value) : ZabbixNotFoundException.ForName(_objectType ?? "object", Name ?? string.Empty);

    private static InvalidOperationException Mocked() => new("The resource was built for mocking, and this member is not overridden.");
}
