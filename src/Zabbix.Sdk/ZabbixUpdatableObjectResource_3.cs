// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Represents one object of an API client that the API can change and delete, by its id,
/// <c>zabbix.Items.ById(id).UpdateAsync(i =&gt; i.Status = ZabbixItemStatus.Disabled)</c>, or by the name that is unique to it,
/// <c>zabbix.Templates.ByName("Linux by Zabbix agent")</c>. No call is made until it's asked.
/// </summary>
/// <typeparam name="T">The record the API reads the object as.</typeparam>
/// <typeparam name="TId">The object's id type (docs/adr/0034-typed-ids.md).</typeparam>
/// <typeparam name="TUpdate">The request that changes the object.</typeparam>
public class ZabbixUpdatableObjectResource<T, TId, TUpdate> : ZabbixObjectResource<T, TId>
    where T : class
    where TId : struct, IZabbixId<TId>
    where TUpdate : class
{
    private readonly Func<TId, CancellationToken, Task>? _delete;
    private readonly Func<TId, TUpdate>? _request;
    private readonly Func<TUpdate, CancellationToken, Task>? _update;

    /// <summary>Initializes a resource for mocking; every member of a resource built this way is to be overridden.</summary>
    protected ZabbixUpdatableObjectResource()
    {
    }

    internal ZabbixUpdatableObjectResource(TId id, string objectType, Func<TId, CancellationToken, Task<T?>> find, Func<TId, CancellationToken, Task> delete,
        Func<TId, TUpdate> request, Func<TUpdate, CancellationToken, Task> update)
        : base(id, objectType, find)
    {
        _delete = delete;
        _request = request;
        _update = update;
    }

    internal ZabbixUpdatableObjectResource(string name, string objectType, Func<TId, CancellationToken, Task<T?>> find, Func<string, CancellationToken, Task<T?>> findByName,
        Func<T, TId?> idOf, Func<TId, CancellationToken, Task> delete, Func<TId, TUpdate> request, Func<TUpdate, CancellationToken, Task> update)
        : base(name, objectType, find, findByName, idOf)
    {
        _delete = delete;
        _request = request;
        _update = update;
    }

    /// <summary>
    /// Changes the object: the request names it by <see cref="ZabbixObjectResource{T, TId}.Id"/>, read first in one call filtered by
    /// the name when the resource was reached by name, and <paramref name="configure"/> sets the fields to change. What it leaves
    /// unset isn't sent, so the server keeps it.
    /// </summary>
    /// <param name="configure">Sets the fields to change: <c>i =&gt; i.Status = ZabbixItemStatus.Disabled</c>.</param>
    /// <param name="cancellationToken">A token that cancels the call.</param>
    /// <returns>A task that completes when the server has changed the object.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixNotFoundException">The resource was reached by name, and the server has no object of that name. Nothing is changed.</exception>
    /// <exception cref="ZabbixApiException">The server refused the change, or has no object with this id that the caller may change.</exception>
    /// <exception cref="InvalidOperationException">The resource was built for mocking, and this member isn't overridden.</exception>
    public virtual Task UpdateAsync(Action<TUpdate> configure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        if (_request is null || _update is null) throw new InvalidOperationException("The resource was built for mocking, and this member is not overridden.");
        return UpdateCoreAsync(configure, _request, _update, cancellationToken);
    }

    /// <summary>Deletes the object, reading its id first in one call filtered by the name when the resource was reached by name.</summary>
    /// <param name="cancellationToken">A token that cancels the call.</param>
    /// <returns>A task that completes when the server has deleted it.</returns>
    /// <exception cref="ZabbixNotFoundException">The resource was reached by name, and the server has no object of that name. Nothing is deleted.</exception>
    /// <exception cref="ZabbixApiException">The server refused, or has no object with this id that the caller may delete.</exception>
    /// <exception cref="InvalidOperationException">The resource was built for mocking, and this member isn't overridden.</exception>
    public virtual async Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        Func<TId, CancellationToken, Task> delete = _delete ?? throw new InvalidOperationException("The resource was built for mocking, and this member is not overridden.");
        await delete(await IdAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    // The argument checks above run when the call is made, not when its task is awaited (TAP: a usage error is synchronous).
    private async Task UpdateCoreAsync(Action<TUpdate> configure, Func<TId, TUpdate> request, Func<TUpdate, CancellationToken, Task> update, CancellationToken cancellationToken)
    {
        TUpdate changes = request(await IdAsync(cancellationToken).ConfigureAwait(false));
        configure(changes);
        await update(changes, cancellationToken).ConfigureAwait(false);
    }
}
