// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Describes one kind of object <c>Add-ZbxTag</c> and <c>Remove-ZbxTag</c> change: how to read its objects with their
/// tags, and the update that carries a new list of them. Every <c>.update</c> with tags replaces the whole list, so the
/// two commands read it first.
/// </summary>
internal abstract class ZabbixTagTarget
{
    /// <summary>The kinds of object that carry tags of their own.</summary>
    public static IReadOnlyList<ZabbixTagTarget> All { get; } =
    [
        new ZabbixTagTarget<ZabbixHost, ZabbixHostUpdateRequest>(host => host.Tags, (id, tags) => new() { HostId = id, Tags = tags }, request => request.HostId.Value,
            (client, ids, token) => client.Hosts.ListAsync(new ZabbixHostGetParameters { HostIds = [.. ids], SelectTags = ZabbixOutput.Extend }, token),
            (client, requests, options, token) => client.Hosts.UpdateAsync(requests, options, token)),
        new ZabbixTagTarget<ZabbixTemplate, ZabbixTemplateUpdateRequest>(template => template.Tags, (id, tags) => new() { TemplateId = id, Tags = tags }, request => request.TemplateId.Value,
            (client, ids, token) => client.Templates.ListAsync(new ZabbixTemplateGetParameters { TemplateIds = [.. ids], SelectTags = ZabbixOutput.Extend }, token),
            (client, requests, options, token) => client.Templates.UpdateAsync(requests, options, token)),
        new ZabbixTagTarget<ZabbixItem, ZabbixItemUpdateRequest>(item => item.Tags, (id, tags) => new() { ItemId = id, Tags = tags }, request => request.ItemId.Value,
            (client, ids, token) => client.Items.ListAsync(new ZabbixItemGetParameters { ItemIds = [.. ids], SelectTags = ZabbixOutput.Extend }, token),
            (client, requests, options, token) => client.Items.UpdateAsync(requests, options, token)),
        new ZabbixTagTarget<ZabbixTrigger, ZabbixTriggerUpdateRequest>(trigger => trigger.Tags, (id, tags) => new() { TriggerId = id, Tags = tags }, request => request.TriggerId.Value,
            (client, ids, token) => client.Triggers.ListAsync(new ZabbixTriggerGetParameters { TriggerIds = [.. ids], SelectTags = ZabbixOutput.Extend }, token),
            (client, requests, options, token) => client.Triggers.UpdateAsync(requests, options, token)),
        new ZabbixTagTarget<ZabbixHttpTest, ZabbixHttpTestUpdateRequest>(test => test.Tags, (id, tags) => new() { HttpTestId = id, Tags = tags }, request => request.HttpTestId.Value,
            (client, ids, token) => client.HttpTests.ListAsync(new ZabbixHttpTestGetParameters { HttpTestIds = [.. ids], SelectTags = ZabbixOutput.Extend }, token),
            (client, requests, options, token) => client.HttpTests.UpdateAsync(requests, options, token)),
        new ZabbixTagTarget<ZabbixService, ZabbixServiceUpdateRequest>(service => service.Tags, (id, tags) => new() { ServiceId = id, Tags = tags }, request => request.ServiceId.Value,
            (client, ids, token) => client.Services.ListAsync(new ZabbixServiceGetParameters { ServiceIds = [.. ids], SelectTags = ZabbixOutput.Extend }, token),
            (client, requests, options, token) => client.Services.UpdateAsync(requests, options, token)),
        new ZabbixTagTarget<ZabbixItemPrototype, ZabbixItemPrototypeUpdateRequest>(item => item.Tags, (id, tags) => new() { ItemId = id, Tags = tags }, request => request.ItemId.Value,
            (client, ids, token) => client.ItemPrototypes.ListAsync(new ZabbixItemPrototypeGetParameters { ItemIds = [.. ids], SelectTags = ZabbixOutput.Extend }, token),
            (client, requests, options, token) => client.ItemPrototypes.UpdateAsync(requests, options, token)),
        new ZabbixTagTarget<ZabbixTriggerPrototype, ZabbixTriggerPrototypeUpdateRequest>(trigger => trigger.Tags, (id, tags) => new() { TriggerId = id, Tags = tags }, request => request.TriggerId.Value,
            (client, ids, token) => client.TriggerPrototypes.ListAsync(new ZabbixTriggerPrototypeGetParameters { TriggerIds = [.. ids], SelectTags = ZabbixOutput.Extend }, token),
            (client, requests, options, token) => client.TriggerPrototypes.UpdateAsync(requests, options, token)),
        new ZabbixTagTarget<ZabbixHostPrototype, ZabbixHostPrototypeUpdateRequest>(host => host.Tags, (id, tags) => new() { HostId = id, Tags = tags }, request => request.HostId.Value,
            (client, ids, token) => client.HostPrototypes.ListAsync(new ZabbixHostPrototypeGetParameters { HostIds = [.. ids], SelectTags = ZabbixOutput.Extend }, token),
            (client, requests, options, token) => client.HostPrototypes.UpdateAsync(requests, options, token)),
    ];

    /// <summary>The kinds of object, as a message lists them.</summary>
    public static string Kinds => string.Join(", ", All.Select(target => target.Noun));

    /// <summary>The object as a message names it (<c>host</c>, <c>item prototype</c>).</summary>
    public abstract string Noun { get; }

    /// <summary>A round of this kind's objects for one command, empty.</summary>
    public abstract IZabbixTagRound NewRound();
}

/// <summary>Provides the objects of one kind that wait for <c>Add-ZbxTag</c> or <c>Remove-ZbxTag</c> to change them.</summary>
internal interface IZabbixTagRound
{
    /// <summary>The kind.</summary>
    ZabbixTagTarget Target { get; }

    /// <summary>How many objects wait.</summary>
    int Count { get; }

    /// <summary>Takes <paramref name="value"/>, once, when it is an object of this kind.</summary>
    /// <param name="value">What the caller gave.</param>
    /// <returns><see langword="false"/> when it is of another kind.</returns>
    bool TryAdd(object value);

    /// <summary>Changes the waiting objects' tags, and leaves none waiting.</summary>
    /// <param name="command">The command.</param>
    void Flush(ZabbixTagCommand command);
}

/// <summary>Describes the tags of <typeparamref name="TEntity"/> objects.</summary>
/// <typeparam name="TEntity">The read record.</typeparam>
/// <typeparam name="TRequest">The update's record.</typeparam>
internal sealed class ZabbixTagTarget<TEntity, TRequest>(
    Func<TEntity, IReadOnlyList<ZabbixTag>?> tagsOf,
    Func<ulong, IReadOnlyList<ZabbixTagRequest>, TRequest> update,
    Func<TRequest, ulong> idOf,
    Func<ZabbixClient, IReadOnlyList<ulong>, CancellationToken, Task<IReadOnlyList<TEntity>>> read,
    Func<ZabbixClient, IReadOnlyList<TRequest>, ZabbixBatchOptions, CancellationToken, Task> write) : ZabbixTagTarget
    where TEntity : class
{
    /// <inheritdoc/>
    public override string Noun => ZabbixEntities.Of<TEntity>().Noun;

    /// <inheritdoc/>
    public override IZabbixTagRound NewRound() => new Round(this);

    private sealed class Round(ZabbixTagTarget<TEntity, TRequest> target) : IZabbixTagRound
    {
        private readonly List<ZabbixReference<TEntity>> _waiting = [];

        public ZabbixTagTarget Target => target;

        public int Count => _waiting.Count;

        public bool TryAdd(object value)
        {
            ZabbixReference<TEntity>? reference = value as ZabbixReference<TEntity> ?? (value is TEntity entity ? ZabbixReference<TEntity>.Of(entity) : null);
            if (reference is null) return false;
            if (!_waiting.Contains(reference)) _waiting.Add(reference);
            return true;
        }

        public void Flush(ZabbixTagCommand command)
        {
            if (_waiting.Count == 0) return;
            ZabbixReference<TEntity>[] arrived = [.. _waiting];
            _waiting.Clear();
            command.Change(target, arrived);
        }
    }

    /// <summary>Reads the objects of <paramref name="ids"/> with their tags.</summary>
    /// <param name="client">The server's client.</param>
    /// <param name="ids">The ids.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<IReadOnlyList<TEntity>> ReadAsync(ZabbixClient client, IReadOnlyList<ulong> ids, CancellationToken cancellationToken) => read(client, ids, cancellationToken);

    /// <summary>The tags <paramref name="entity"/> carries itself.</summary>
    /// <param name="entity">An object as read.</param>
    public IReadOnlyList<ZabbixTag> TagsOf(TEntity entity) => tagsOf(entity) ?? [];

    /// <summary>The update that leaves the object <paramref name="id"/> with <paramref name="tags"/>.</summary>
    /// <param name="id">The object's id.</param>
    /// <param name="tags">Its whole new list.</param>
    public TRequest Update(ulong id, IReadOnlyList<ZabbixTagRequest> tags) => update(id, tags);

    /// <summary>The id of the object <paramref name="request"/> updates.</summary>
    /// <param name="request">An update.</param>
    public ulong IdOf(TRequest request) => idOf(request);

    /// <summary>Sends the updates.</summary>
    /// <param name="client">The server's client.</param>
    /// <param name="requests">The updates.</param>
    /// <param name="options">How they are batched.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task WriteAsync(ZabbixClient client, IReadOnlyList<TRequest> requests, ZabbixBatchOptions options, CancellationToken cancellationToken) => write(client, requests, options, cancellationToken);
}
