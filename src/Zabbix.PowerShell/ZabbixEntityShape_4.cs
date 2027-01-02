// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>Provides an entity's selections as its own typed queries (<see cref="ZabbixEntityShape.Create"/>).</summary>
/// <typeparam name="TEntity">The read model record.</typeparam>
/// <typeparam name="TWhere">The conditions the entity's query takes.</typeparam>
/// <typeparam name="TSort">The fields the entity's query sorts by.</typeparam>
/// <typeparam name="TParameters">The entity's <c>*GetParameters</c>.</typeparam>
internal sealed class ZabbixEntityShape<TEntity, TWhere, TSort, TParameters>(
    string api, string idField, string nameField, Func<TEntity, ulong?> idOf, Func<TEntity, string?> nameOf,
    Func<ZabbixClient, ZabbixQuery<TEntity, TWhere, TSort, TParameters>> query,
    Func<TWhere, IReadOnlyList<ulong>, ZabbixCondition<TEntity>> withId,
    Func<TWhere, IReadOnlyList<string>, ZabbixCondition<TEntity>>? named,
    Func<TWhere, string, ZabbixSearch<TEntity>>? like,
    Action<TParameters> brief,
    Func<TParameters, TParameters> copy,
    Action<TParameters>? forView) : ZabbixEntityShape<TEntity>(api, idField, nameField, idOf, nameOf, typeof(TParameters), nameFilterable: named is not null)
    where TParameters : class, IZabbixGetParameters
{
    /// <inheritdoc/>
    public override Task<IReadOnlyList<TEntity>> SelectByNameAsync(ZabbixClient client, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(names);
        ZabbixQuery<TEntity, TWhere, TSort, TParameters> all = query(client);
        // Where the filter refuses the name, a pattern with no '*' in it compares the whole name ignoring case, so the
        // answer holds every object the caller then matches ordinally.
        return (names.Count == 0 ? all : named is null ? Like(all, names) : all.Where(where => named(where, names))).Configure(brief).ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override Task<IReadOnlyList<TEntity>> SelectStartingWithAsync(ZabbixClient client, string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        ZabbixQuery<TEntity, TWhere, TSort, TParameters> all = query(client);
        // a pattern, not StartsWith: a '*' the user typed is the API's own wildcard
        return (text.Length == 0 ? all : Like(all, [text + "*"])).Take(limit).Configure(brief).ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override Task<IReadOnlyList<TEntity>> SelectByIdAsync(ZabbixClient client, IReadOnlyList<ulong> ids, CancellationToken cancellationToken)
    {
        ZabbixQuery<TEntity, TWhere, TSort, TParameters> selected = WithId(client, ids);
        return (forView is null ? selected : selected.Configure(forView)).ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override IZabbixGetParameters Everything(ZabbixClient client, int? limit) => Parameters(query(client), limit)!;

    /// <inheritdoc/>
    public override IZabbixGetParameters ById(ZabbixClient client, IReadOnlyList<ulong> ids) => Parameters(WithId(client, ids), limit: null)!;

    /// <inheritdoc/>
    public override IZabbixGetParameters? ByName(ZabbixClient client, IReadOnlyList<string> names, int? limit)
        => named is null ? null : Parameters(query(client).Where(where => named(where, names)), limit);

    /// <inheritdoc/>
    public override IZabbixGetParameters ByPattern(ZabbixClient client, IReadOnlyList<string> patterns, int? limit) => Parameters(Like(query(client), patterns), limit)!;

    /// <inheritdoc/>
    public override IZabbixGetParameters ForView(IZabbixGetParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (forView is null) return parameters;
        // a copy: a -Filter's record is the user's own
        TParameters shown = copy((TParameters)parameters);
        forView(shown);
        return shown;
    }

    // No ids select every object, as the option left out does.
    private ZabbixQuery<TEntity, TWhere, TSort, TParameters> WithId(ZabbixClient client, IReadOnlyList<ulong> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return ids.Count == 0 ? query(client) : query(client).Where(where => withId(where, ids));
    }

    // Any of the patterns. An object named by its id has no name to search, and is read whole for the caller to match.
    private ZabbixQuery<TEntity, TWhere, TSort, TParameters> Like(ZabbixQuery<TEntity, TWhere, TSort, TParameters> all, IReadOnlyList<string> patterns)
        => like is null ? all : all.Where(where => patterns.Select(pattern => like(where, pattern)).Aggregate(static (any, next) => any | next));

    // null when no object can match, which a query answers without a call
    private static TParameters? Parameters(ZabbixQuery<TEntity, TWhere, TSort, TParameters> selected, int? limit)
        => (limit is { } most ? selected.Take(most) : selected).ToParameters();
}
