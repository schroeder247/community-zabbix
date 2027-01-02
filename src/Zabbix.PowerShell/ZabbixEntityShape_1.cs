// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// Describes what the module needs to know about one API object to turn a name or a piped object into its id and to
/// complete names: the API's name for it (<c>host</c>), its id and name fields on the wire (<c>hostid</c>, <c>host</c>),
/// how to read them off a record, and its selections, each one of the SDK's typed queries. The generator emits one per
/// entity into <see cref="ZabbixEntities"/>.
/// </summary>
/// <typeparam name="TEntity">The read model record.</typeparam>
internal abstract class ZabbixEntityShape<TEntity>
{
    /// <summary>The shape of <typeparamref name="TEntity"/>.</summary>
    /// <param name="api">The API object's name, the method prefix (<c>host</c> for <c>host.get</c>).</param>
    /// <param name="idField">The id field on the wire.</param>
    /// <param name="nameField">The field a user names the object by.</param>
    /// <param name="idOf">Reads the id off a record.</param>
    /// <param name="nameOf">Reads the name off a record.</param>
    /// <param name="parametersType">The entity's <c>*GetParameters</c> type.</param>
    /// <param name="nameFilterable">Whether the <c>.get</c>'s <c>filter</c> takes <paramref name="nameField"/>.</param>
    private protected ZabbixEntityShape(
        string api, string idField, string nameField, Func<TEntity, ulong?> idOf, Func<TEntity, string?> nameOf, Type parametersType, bool nameFilterable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(api);
        ArgumentException.ThrowIfNullOrWhiteSpace(idField);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameField);
        ArgumentNullException.ThrowIfNull(idOf);
        ArgumentNullException.ThrowIfNull(nameOf);
        ArgumentNullException.ThrowIfNull(parametersType);
        Api = api;
        ParametersType = parametersType;
        NameFilterable = nameFilterable;
        IdField = idField;
        IdMember = typeof(TEntity).GetProperties().FirstOrDefault(property => property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute), inherit: true)
            .OfType<System.Text.Json.Serialization.JsonPropertyNameAttribute>().Any(name => name.Name == idField))?.Name ?? idField;
        NameField = nameField;
        IdOf = idOf;
        NameOf = nameOf;
    }

    /// <summary>The API object's name (<c>host</c>).</summary>
    public string Api { get; }

    /// <summary>The entity's <c>*GetParameters</c> type (<c>ZabbixHostGetParameters</c>).</summary>
    public Type ParametersType { get; }

    /// <summary>The object as a message names it (<c>host group</c> for <c>hostgroup</c>): <see cref="ZabbixEntityShape.NounOf"/>.</summary>
    public string Noun => ZabbixEntityShape.NounOf(Api);

    /// <summary>The id field on the wire (<c>hostid</c>).</summary>
    public string IdField { get; }

    /// <summary>The record's own name for its id (<c>UserGroupId</c> for <c>usrgrpid</c>): the property a row carries the id by.</summary>
    public string IdMember { get; }

    /// <summary>The field a user names the object by (<c>host</c>).</summary>
    public string NameField { get; }

    /// <summary>
    /// Whether the <c>.get</c>'s <c>filter</c> takes <see cref="NameField"/>; where it doesn't (<c>mfa.get</c>,
    /// <c>userdirectory.get</c>), a name is selected by <c>search</c> and matched exactly here.
    /// </summary>
    public bool NameFilterable { get; }

    /// <summary>Reads the id off a record.</summary>
    public Func<TEntity, ulong?> IdOf { get; }

    /// <summary>Reads the name off a record.</summary>
    public Func<TEntity, string?> NameOf { get; }

    /// <summary>The objects named any of <paramref name="names"/>, exactly as Zabbix stores the name (every object when the list is empty), with the id and name fields only.</summary>
    /// <param name="client">The server's client.</param>
    /// <param name="names">The names; empty for all.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public abstract Task<IReadOnlyList<TEntity>> SelectByNameAsync(ZabbixClient client, IReadOnlyList<string> names, CancellationToken cancellationToken);

    /// <summary>
    /// At most <paramref name="limit"/> objects whose name starts with <paramref name="text"/>, case-insensitively (a
    /// <c>*</c> in it is a wildcard), with the id and name fields only: what tab completion asks for.
    /// </summary>
    /// <param name="client">The server's client.</param>
    /// <param name="text">The start of the name; empty for any.</param>
    /// <param name="limit">The most objects answered.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public abstract Task<IReadOnlyList<TEntity>> SelectStartingWithAsync(ZabbixClient client, string text, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The full objects named any of <paramref name="ids"/>, with every field the API answers by default, the same as
    /// <c>Get-Zbx&lt;Entity&gt; -Id</c>. <c>New-Zbx&lt;Entity&gt;</c> and <c>Set-Zbx&lt;Entity&gt;</c> read back through it,
    /// in one call for the whole batch, so they return the created or updated entity rather than a bare id.
    /// </summary>
    /// <param name="client">The server's client.</param>
    /// <param name="ids">The ids.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public abstract Task<IReadOnlyList<TEntity>> SelectByIdAsync(ZabbixClient client, IReadOnlyList<ulong> ids, CancellationToken cancellationToken);

    // What Get-Zbx<Entity> selects by, each the parameters of one query (ZabbixQuery.ToParameters), for the command to add
    // its other parameters to: an instance of the entity's own *GetParameters, which the caller casts it to.

    /// <summary>The query for every object, as its get's parameters.</summary>
    /// <param name="client">The server's client.</param>
    /// <param name="limit">The most objects to read, or <see langword="null"/> for all.</param>
    public abstract IZabbixGetParameters Everything(ZabbixClient client, int? limit);

    /// <summary>The query for the objects of these ids, as its get's parameters.</summary>
    /// <param name="client">The server's client.</param>
    /// <param name="ids">The ids.</param>
    public abstract IZabbixGetParameters ById(ZabbixClient client, IReadOnlyList<ulong> ids);

    /// <summary>
    /// The query for the objects of these names, exactly as Zabbix stores them, as its get's parameters;
    /// <see langword="null"/> where the get's filter refuses the name, or no object can have any of them.
    /// </summary>
    /// <param name="client">The server's client.</param>
    /// <param name="names">The names.</param>
    /// <param name="limit">The most objects to read, or <see langword="null"/> for all.</param>
    public abstract IZabbixGetParameters? ByName(ZabbixClient client, IReadOnlyList<string> names, int? limit);

    /// <summary>The query for the objects whose name is like any of these patterns (<c>*</c> is any text, and case is ignored), as its get's parameters.</summary>
    /// <param name="client">The server's client.</param>
    /// <param name="patterns">The patterns.</param>
    /// <param name="limit">The most objects to read, or <see langword="null"/> for all.</param>
    public abstract IZabbixGetParameters ByPattern(ZabbixClient client, IReadOnlyList<string> patterns, int? limit);

    /// <summary>
    /// <paramref name="parameters"/> with the select options the object's view names other objects by: an item's hosts, a
    /// user's role, by id and name. The object itself holds only their ids, which no view shows
    /// (docs/adr/0031-human-centred-views.md). An option the parameters set already is kept.
    /// </summary>
    /// <param name="parameters">The selection, an instance of the entity's own <c>*GetParameters</c> type.</param>
    /// <returns>The parameters to send, of the same type.</returns>
    public abstract IZabbixGetParameters ForView(IZabbixGetParameters parameters);
}
