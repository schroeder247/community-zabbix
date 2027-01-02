// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Community.Zabbix;

/// <summary>
/// Represents one host, by its technical name, <c>zabbix.Hosts.ByName("web-01")</c>, or by its id, <c>zabbix.Hosts.ById(10084)</c>: the
/// same resource either way. Read it, change it, delete it, reach its items by key (<c>host.Items.ByKey("system.uptime")</c>), or ask
/// it and every item of the host answers. No call is made until it's asked.
/// </summary>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public class ZabbixHostResource : ZabbixResource
{
    private string DebuggerDisplay => Id is { } id ? $"host {id}" : $"host {HostName ?? "(any)"}";

    private static readonly ZabbixOutput<ZabbixHost> s_hostIdField = [ZabbixHostFields.HostId];

    // Null only in a resource built for mocking, whose members are overridden.
    private readonly ZabbixItemCollection? _items;

    /// <summary>Initializes a host resource for mocking; every member of a resource built this way is to be overridden.</summary>
    protected ZabbixHostResource()
    {
    }

    internal ZabbixHostResource(ZabbixClient client, ZabbixSelection selection) : base(client, selection)
    {
        if (!selection.HasHost) throw new ArgumentException("A host resource is selected by its host.", nameof(selection));
        _items = new ZabbixItemCollection(this);
    }

    /// <summary>The host's id, when the resource was reached by it or by enumerating hosts; <see langword="null"/> when it was reached by name.</summary>
    public virtual ZabbixHostId? Id => Selection.HostId;

    /// <summary>The host's technical name, when the resource was reached by it or by enumerating hosts; <see langword="null"/> when it was reached by id.</summary>
    public virtual string? HostName => Selection.Host;

    /// <summary>
    /// The host's items: reach one by its key, <c>Items.ByKey("system.uptime")</c> or <c>Items.ByKey(key)</c>, or enumerate them. No call
    /// is made until it's asked.
    /// </summary>
    /// <exception cref="InvalidOperationException">The resource was built for mocking, and this member isn't overridden.</exception>
    public virtual ZabbixItemCollection Items => _items ?? throw new InvalidOperationException("The resource was built for mocking, and this member is not overridden.");

    /// <summary>Reads the host; reached through a host group, only while it's in the group.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The host, as <c>host.get</c> returns it.</returns>
    /// <exception cref="ZabbixNotFoundException">The host does not exist, or is not in the host group the resource was reached through, which the message names.</exception>
    public virtual async Task<ZabbixHost> GetAsync(CancellationToken cancellationToken = default)
        => await FindAsync(cancellationToken).ConfigureAwait(false) ?? throw await HostAbsenceAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Reads the host, if there is one; reached through a host group, only while it's in the group.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The host, or <see langword="null"/> when the server has none of this name or id that the caller may read, or none in the
    /// host group the resource was reached through.
    /// </returns>
    public virtual async Task<ZabbixHost?> FindAsync(CancellationToken cancellationToken = default)
    {
        if (await HostGetAsync(cancellationToken).ConfigureAwait(false) is not { } get) return null;
        return ZabbixLookup.Single(await Client.Hosts.ListAsync(get, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Reads the host with the fields and related objects <paramref name="configure"/> asks for, its tags or its interfaces,
    /// say; reached through a host group, only while it's in the group.
    /// </summary>
    /// <param name="configure">
    /// Selects fields and related objects, for example <c>p =&gt; p.SelectTags = ZabbixOutput.Extend</c>. The resource identifies the host.
    /// </param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The host, as <c>host.get</c> returns it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixNotFoundException">The host does not exist, or is not in the host group the resource was reached through, which the message names.</exception>
    public virtual Task<ZabbixHost> GetAsync(Action<ZabbixHostReadOptions> configure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return GetCoreAsync(configure, cancellationToken);
    }

    private async Task<ZabbixHost> GetCoreAsync(Action<ZabbixHostReadOptions> configure, CancellationToken cancellationToken)
        => await FindAsync(configure, cancellationToken).ConfigureAwait(false) ?? throw await HostAbsenceAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Reads the host, if there is one, with the fields and related objects <paramref name="configure"/> asks for; reached
    /// through a host group, only while it's in the group.
    /// </summary>
    /// <param name="configure">What to read, as <see cref="GetAsync(Action{ZabbixHostReadOptions}, CancellationToken)"/> takes it.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>
    /// The host, or <see langword="null"/> when the server has none of this name or id that the caller may read, or none in the
    /// host group the resource was reached through.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
    public virtual Task<ZabbixHost?> FindAsync(Action<ZabbixHostReadOptions> configure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return FindCoreAsync(configure, cancellationToken);
    }

    private async Task<ZabbixHost?> FindCoreAsync(Action<ZabbixHostReadOptions> configure, CancellationToken cancellationToken)
    {
        if (await HostGetAsync(cancellationToken).ConfigureAwait(false) is not { } selected) return null;
        configure(new ZabbixHostReadOptions(selected));
        return ZabbixLookup.Single(await Client.Hosts.ListAsync(selected, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Adds tags to the host beside the tags it has, which an update's <c>Tags</c> would replace: reads the host's tags, then
    /// sends them back with those of <paramref name="tags"/> it lacks. A tag it has with the same value is kept once, and when
    /// it has them all nothing is sent.
    /// </summary>
    /// <param name="tags">The tags to add.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the server has changed the host.</returns>
    /// <remarks>The read and the write are two calls: a change another client makes to the host's tags between them is lost.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="tags"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixNotFoundException">The host does not exist, or is not in the host group the resource was reached through.</exception>
    /// <exception cref="ZabbixApiException">The server refused the change.</exception>
    public virtual Task AddTagsAsync(IReadOnlyList<ZabbixTagRequest> tags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return AddTagsCoreAsync(tags, cancellationToken);
    }

    private async Task AddTagsCoreAsync(IReadOnlyList<ZabbixTagRequest> tags, CancellationToken cancellationToken)
    {
        ZabbixHost host = await GetAsync(static get => { get.Output = s_hostIdField; get.SelectTags = ZabbixOutput.Extend; }, cancellationToken).ConfigureAwait(false);
        List<ZabbixTagRequest> all = [.. (host.Tags ?? []).Select(static tag => tag.ToRequest())];
        int had = all.Count;
        foreach (ZabbixTagRequest tag in tags)
            if (!all.Contains(tag)) all.Add(tag);
        if (all.Count == had) return;
        await Client.Hosts.UpdateAsync(new ZabbixHostUpdateRequest(host.HostId ?? throw Selection.AbsentHost()) { Tags = all }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes the host; reached through a host group, only while it's in the group.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the server has deleted it.</returns>
    /// <exception cref="ZabbixNotFoundException">
    /// The resource was reached by name, and the host does not exist; or it was reached through a host group, and the host is not
    /// in it. Nothing is deleted.
    /// </exception>
    /// <exception cref="ZabbixApiException">The server refused, or the resource was reached by id and the server has no host with it.</exception>
    public virtual async Task DeleteAsync(CancellationToken cancellationToken = default)
        => await Client.Hosts.DeleteAsync(await IdAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Changes the host: names it by its id in a <c>host.update</c> request, reading the id first when the resource was reached by
    /// name or through a host group, and lets <paramref name="configure"/> set the fields to change. What it leaves unset isn't
    /// sent, so the server keeps it.
    /// </summary>
    /// <param name="configure">Sets the fields to change: <c>h =&gt; h.Status = ZabbixHostStatus.Disabled</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the server has changed the host.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixNotFoundException">
    /// The resource was reached by name, and the host does not exist; or it was reached through a host group, and the host is not
    /// in it. Nothing is changed.
    /// </exception>
    /// <exception cref="ZabbixApiException">The server refused the change, or the resource was reached by id and the server has no host with it.</exception>
    public virtual Task UpdateAsync(Action<ZabbixHostUpdateRequest> configure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return UpdateCoreAsync(configure, cancellationToken);
    }

    private async Task UpdateCoreAsync(Action<ZabbixHostUpdateRequest> configure, CancellationToken cancellationToken)
    {
        var request = new ZabbixHostUpdateRequest(await IdAsync(cancellationToken).ConfigureAwait(false));
        configure(request);
        await Client.Hosts.UpdateAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the rules a copy imports under when the caller names none: what is missing of the host and of what it holds is
    /// created, and nothing that exists is changed.
    /// </summary>
    public static ZabbixConfigurationImportRuleRequest CopyRules { get; } = Rules(updateExisting: false);

    /// <summary>
    /// Gets the rules that also update what exists: a host already named as the copy, and its items, triggers, graphs,
    /// discovery rules, value maps and web scenarios, take the copy's values.
    /// </summary>
    public static ZabbixConfigurationImportRuleRequest OverwriteCopyRules { get; } = Rules(updateExisting: true);

    private static ZabbixConfigurationImportRuleRequest Rules(bool updateExisting) => new()
    {
        Hosts = new() { CreateMissing = true, UpdateExisting = updateExisting },
        Items = new() { CreateMissing = true, UpdateExisting = updateExisting },
        Triggers = new() { CreateMissing = true, UpdateExisting = updateExisting },
        Graphs = new() { CreateMissing = true, UpdateExisting = updateExisting },
        DiscoveryRules = new() { CreateMissing = true, UpdateExisting = updateExisting },
        ValueMaps = new() { CreateMissing = true, UpdateExisting = updateExisting },
        HttpTests = new() { CreateMissing = true, UpdateExisting = updateExisting },
        TemplateLinkage = new() { CreateMissing = true },
    };

    /// <summary>
    /// Copies the host to a new technical name on the same server: exports it (<c>configuration.export</c>) in JSON, renames
    /// it and its references in the document (<see cref="ZabbixConfigurationDocument.RenameHost"/>), imports the result
    /// (<c>configuration.import</c>), creating what is missing, and reads the copy back. Items, triggers, graphs, discovery
    /// rules, value maps, web scenarios, macros, tags, interfaces and linked templates come along; a host already named
    /// <paramref name="newName"/> is left as it is, and only what it lacks is created.
    /// </summary>
    /// <param name="newName">The copy's technical and visible name.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The copy, as <c>host.get</c> reads it by its new name.</returns>
    /// <exception cref="ArgumentException"><paramref name="newName"/> is <see langword="null"/>, empty or white space.</exception>
    /// <exception cref="ZabbixNotFoundException">The host does not exist, or is not in the host group the resource was reached through; or the copy can't be read back.</exception>
    /// <exception cref="ZabbixApiException">The server refused the export or the import.</exception>
    /// <exception cref="InvalidDataException">The host was read without its technical name.</exception>
    public virtual Task<ZabbixHost> CopyAsync(string newName, CancellationToken cancellationToken = default)
        => CopyAsync(newName, CopyRules, cancellationToken);

    /// <summary>
    /// Copies the host to a new technical name on the same server, as <see cref="CopyAsync(string, CancellationToken)"/>
    /// does, importing the copy under <paramref name="rules"/>: <see cref="OverwriteCopyRules"/> updates what exists of a host
    /// already named <paramref name="newName"/>.
    /// </summary>
    /// <param name="newName">The copy's technical and visible name.</param>
    /// <param name="rules">What each kind of object does when the copy names one that exists, or does not.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The copy, as <c>host.get</c> reads it by its new name.</returns>
    /// <exception cref="ArgumentException"><paramref name="newName"/> is <see langword="null"/>, empty or white space.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="rules"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixNotFoundException">The host does not exist, or is not in the host group the resource was reached through; or the copy can't be read back.</exception>
    /// <exception cref="ZabbixApiException">The server refused the export or the import.</exception>
    /// <exception cref="InvalidDataException">The host was read without its technical name.</exception>
    public virtual Task<ZabbixHost> CopyAsync(string newName, ZabbixConfigurationImportRuleRequest rules, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        ArgumentNullException.ThrowIfNull(rules);
        return CopyCoreAsync(newName, rules, cancellationToken);
    }

    private async Task<ZabbixHost> CopyCoreAsync(string newName, ZabbixConfigurationImportRuleRequest rules, CancellationToken cancellationToken)
    {
        ZabbixHost source = await GetAsync(cancellationToken).ConfigureAwait(false);
        ZabbixHostId id = source.HostId ?? throw Selection.AbsentHost();
        string name = source.HostName ?? throw new InvalidDataException($"The server answered the read of host {id} without its technical name.");
        ZabbixConfigurationDocument document = await Client.Configuration.ExportDocumentAsync(new ZabbixConfigurationExportOptionRequest { Hosts = [id.Value] }, cancellationToken).ConfigureAwait(false);
        // The server's own export: a secret that reads as the placeholder is the value the server holds, and the copy keeps it.
        await Client.Configuration.ImportDocumentAsync(document.RenameHost(name, newName), rules, allowRedacted: true, cancellationToken).ConfigureAwait(false);
        return await Client.Hosts.GetByNameAsync(newName, cancellationToken).ConfigureAwait(false);
    }

    // The id the resource was reached by, or the one host.get answers for its name. Through a host group the host is read in the
    // group even when its id is known (a resource a group's enumeration made), so a write never reaches a host outside it.
    internal async Task<ZabbixHostId> IdAsync(CancellationToken cancellationToken)
        => Selection is { HostId: { } id, HasGroup: false } ? id : (await GetAsync(cancellationToken).ConfigureAwait(false)).HostId ?? throw Selection.AbsentHost();

    /// <summary>Reads a typed item's last value.</summary>
    /// <typeparam name="T">The item's value type.</typeparam>
    /// <param name="key">The item's key.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ZabbixNotFoundException">The host or the item doesn't exist, or the item has no value in its history.</exception>
    /// <exception cref="FormatException">The value isn't a <typeparamref name="T"/>.</exception>
    public virtual async Task<T> GetLastAsync<T>(ZabbixItemKey<T> key, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
        => key.ParseValue((await Items.ByKey(key.Key).GetLastAsync(cancellationToken).ConfigureAwait(false)).Value);

    /// <summary>Reads a typed item's last value and when it was collected, or <see langword="null"/> when its history holds none (as <see cref="ZabbixItemResource.FindLastAsync"/>).</summary>
    /// <typeparam name="T">The item's value type.</typeparam>
    /// <param name="key">The item's key.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value and its time, or <see langword="null"/>.</returns>
    /// <exception cref="ZabbixNotFoundException">The host or the item doesn't exist.</exception>
    /// <exception cref="FormatException">The value isn't a <typeparamref name="T"/>.</exception>
    public virtual async Task<ZabbixSample<T>?> FindLastAsync<T>(ZabbixItemKey<T> key, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
        => await Items.ByKey(key.Key).FindLastAsync(cancellationToken).ConfigureAwait(false) is { } value
            ? new ZabbixSample<T>(value.Clock, key.ParseValue(value.Value))
            : null;

    /// <summary>
    /// Reads a typed item's history over the last <paramref name="window"/>, oldest first: from <paramref name="window"/> before
    /// the call, on the client's clock, up to now.
    /// </summary>
    /// <typeparam name="T">The item's value type.</typeparam>
    /// <param name="key">The item's key.</param>
    /// <param name="window">How far back to read.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The values and their times.</returns>
    /// <exception cref="ZabbixNotFoundException">The host or the item doesn't exist.</exception>
    public virtual IAsyncEnumerable<ZabbixSample<T>> EnumerateHistoryAsync<T>(ZabbixItemKey<T> key, TimeSpan window, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
        => EnumerateHistoryAsync(key, Client.Time.GetUtcNow() - window, null, cancellationToken);

    /// <summary>Reads a typed item's history from <paramref name="from"/> until now, oldest first.</summary>
    /// <typeparam name="T">The item's value type.</typeparam>
    /// <param name="key">The item's key.</param>
    /// <param name="from">The earliest time to read.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The values and their times.</returns>
    /// <exception cref="ZabbixNotFoundException">The host or the item doesn't exist.</exception>
    public IAsyncEnumerable<ZabbixSample<T>> EnumerateHistoryAsync<T>(ZabbixItemKey<T> key, DateTimeOffset from, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
        => EnumerateHistoryAsync(key, from, null, cancellationToken);

    /// <summary>Reads a typed item's history from <paramref name="from"/> to <paramref name="to"/>, oldest first.</summary>
    /// <typeparam name="T">The item's value type.</typeparam>
    /// <param name="key">The item's key.</param>
    /// <param name="from">The earliest time to read.</param>
    /// <param name="to">The latest time to read; now when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The values and their times.</returns>
    /// <exception cref="ZabbixNotFoundException">The host or the item doesn't exist.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
        Justification = "The window is from and to, as the history.get parameters' TimeFrom and TimeTo are; a Visual Basic caller writes [to].")]
    public virtual async IAsyncEnumerable<ZabbixSample<T>> EnumerateHistoryAsync<T>(ZabbixItemKey<T> key, DateTimeOffset from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
    {
        await foreach (ZabbixValue value in Items.ByKey(key.Key).EnumerateHistoryAsync(from, to, cancellationToken).ConfigureAwait(false))
            yield return new ZabbixSample<T>(value.Clock, key.ParseValue(value.Value));
    }
}
