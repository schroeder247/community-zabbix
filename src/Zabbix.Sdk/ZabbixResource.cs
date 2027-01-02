// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix;

/// <summary>
/// What every resource shares: the client it asks through, and the reads compiled from its selection. Its members are
/// virtual and a derived type has a protected constructor, so a test can stand in for any resource of the tree.
/// </summary>
/// <remarks>
/// A resource reads the latest values, history and trends of the items beneath it (the client, a group, a host, an item). The depth
/// you call at is the scope: the resource compiles itself to the <c>item.get</c> filter, so there is no targeting parameter
/// anywhere. Every read is a stream: history is paged and yields page by page, so a long history never sits in memory
/// whole. The latest values are one <c>item.get</c> reply (the API has no cursor for <c>item.get</c>: no offset and no
/// range filter on <c>itemid</c>), read whole and then yielded, so the depth you call at is also the size of that reply.
/// The streams are cold: each enumeration reads the server again (two <c>await foreach</c> over one
/// <see cref="EnumerateHistoryAsync(DateTimeOffset, DateTimeOffset?, CancellationToken)"/> sequence are two full reads), so
/// materialise a result to share it. The reads and <see cref="Watch(ZabbixWatchPlan)"/> are members of the class, not of a
/// public interface, so a member added later breaks no derived type.
/// </remarks>
public abstract class ZabbixResource
{
    private static readonly ZabbixOutput<ZabbixItem> s_itemHostIdField = [ZabbixItemFields.HostId];
    private static readonly ZabbixOutput<ZabbixHost> s_hostIdField = [ZabbixHostFields.HostId];
    private static readonly ZabbixOutput<ZabbixHostGroup> s_groupIdField = [ZabbixHostGroupFields.GroupId];

    // Null only in a resource built for mocking, whose members are overridden.
    private readonly ZabbixClient? _client;

    /// <summary>Initializes a resource for mocking; every member of a resource built this way is to be overridden.</summary>
    protected ZabbixResource()
    {
        Selection = new ZabbixSelection();
    }

    internal ZabbixResource(ZabbixClient client, ZabbixSelection selection)
    {
        _client = client;
        Selection = selection;
    }

    /// <summary>The client this resource belongs to.</summary>
    /// <exception cref="InvalidOperationException">The resource was built for mocking, and this member isn't overridden.</exception>
    public virtual ZabbixClient Client => _client ?? throw new InvalidOperationException("The resource was built for mocking, and this member is not overridden.");

    internal ZabbixSelection Selection { get; }

    internal ILogger Logger => Client.ResourceLogger;

    /// <summary>The item definitions beneath this resource, with their latest values.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The items, as <c>item.get</c> returns them.</returns>
    /// <exception cref="ZabbixNotFoundException">This resource's host, group or item does not exist, or its host is not in the host group it was reached through.</exception>
    public virtual async IAsyncEnumerable<ZabbixItem> EnumerateItemsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (Selection.Key is not null || Selection.ItemId is not null)
        {
            if (ZabbixLookup.Single(await ReadItemsAsync(cancellationToken).ConfigureAwait(false)) is { } item) yield return item;
            else await ThrowIfAbsentAsync(cancellationToken).ConfigureAwait(false);
            yield break;
        }

        bool any = false;
        await foreach (ZabbixItem item in Client.Items.EnumerateAsync(Selection.ToItemGet(), cancellationToken).ConfigureAwait(false))
        {
            any = true;
            yield return item;
        }
        if (!any) await ThrowIfAbsentAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The items this resource selects, as <c>item.get</c> returns them; empty when there are none, whatever the reason.</summary>
    internal async Task<IReadOnlyList<ZabbixItem>> ReadItemsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ZabbixItem> items = await Client.Items.ListAsync(Selection.ToItemGet(), cancellationToken).ConfigureAwait(false);
        return items.Count == 0 && Selection.Key is { Parameters.Count: > 0 } key ? await SameKeyAsync(key, cancellationToken).ConfigureAwait(false) : items;
    }

    // A key's text is what the API filters on, and a template may quote what a caller doesn't: net.if.in["eth0"] and
    // net.if.in[eth0] are one key. So a key with parameters that wasn't found as written is matched by its parts.
    private async Task<IReadOnlyList<ZabbixItem>> SameKeyAsync(ZabbixItemKey key, CancellationToken cancellationToken)
    {
        IReadOnlyList<ZabbixItem> named = await Client.Items.ListAsync(Selection.ToKeySearch(), cancellationToken).ConfigureAwait(false);
        return [.. named.Where(item => item.Key is { } other && other.Name == key.Name && other.Parameters.SequenceEqual(key.Parameters))];
    }

    /// <summary>
    /// Whether this resource's host, group or item exists on the server (Tester-Doer beside the reads, which throw
    /// <see cref="ZabbixNotFoundException"/> for a missing host, group or item). A host reached through a host group exists
    /// here only while it's in the group. The server itself always exists.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Whether it exists.</returns>
    public virtual async Task<bool> ExistsAsync(CancellationToken cancellationToken = default)
    {
        if (Selection.ItemId is { } itemId) return await Client.Items.FindAsync(itemId, cancellationToken).ConfigureAwait(false) is not null;
        if (Selection.Key is { } itemKey)
        {
            foreach (ZabbixItem _ in await Client.Items.ListAsync(Selection.ToItemGet() with { Output = s_itemHostIdField, SelectHosts = null, Limit = 1 }, cancellationToken).ConfigureAwait(false))
                return true;
            return itemKey.Parameters.Count > 0 && (await SameKeyAsync(itemKey, cancellationToken).ConfigureAwait(false)).Count > 0;
        }
        if (Selection.HasHost) return await HostExistsAsync(groupIds: null, cancellationToken).ConfigureAwait(false);
        if (Selection.HasGroup) return (await GroupIdsAsync(cancellationToken).ConfigureAwait(false)).Count > 0;
        return true;
    }

    /// <summary>
    /// After a read that found nothing: nothing because the group, the host (or the host's place in the group) or the item is
    /// absent throws; nothing on a present host or group is an answer. The group is asked first, so a host is never said to
    /// be outside a group that doesn't exist. An item resource's read filters on its key, so an empty answer on a present host
    /// means the key is not there.
    /// </summary>
    internal async Task ThrowIfAbsentAsync(CancellationToken cancellationToken)
    {
        if (Selection.ItemId is { } itemId) throw ZabbixNotFoundException.ForId("item", itemId.Value);
        IReadOnlyList<ZabbixHostGroupId>? groups = null;
        if (Selection.HasGroup)
        {
            groups = await GroupIdsAsync(cancellationToken).ConfigureAwait(false);
            if (groups.Count == 0) throw Selection.AbsentGroup();
        }
        if (Selection.HasHost && !await HostExistsAsync(groups, cancellationToken).ConfigureAwait(false))
            throw groups is null ? Selection.AbsentHost() : Selection.HostNotInGroup();
        if (Selection is { Key: { } key, HasHost: true })
            throw ZabbixNotFoundException.NoItem(Selection.HostText, key);
    }

    /// <summary>
    /// Why the selection's host was not found where it was asked for, after a read that found nothing: its host group is
    /// absent, or the host is not in the group, or, with no group, the host is absent.
    /// </summary>
    internal async Task<ZabbixNotFoundException> HostAbsenceAsync(CancellationToken cancellationToken)
    {
        if (!Selection.HasGroup) return Selection.AbsentHost();
        return (await GroupIdsAsync(cancellationToken).ConfigureAwait(false)).Count == 0 ? Selection.AbsentGroup() : Selection.HostNotInGroup();
    }

    // The selection's host, whichever way it was asked for (its technical name, its id, or both), and in its host group when
    // it has one: groupIds are the group's ids when they were read already, null to read them here.
    private async Task<bool> HostExistsAsync(IReadOnlyList<ZabbixHostGroupId>? groupIds, CancellationToken cancellationToken)
    {
        if ((groupIds is not null ? Selection.ToHostGet(groupIds) : await HostGetAsync(cancellationToken).ConfigureAwait(false)) is not { } get) return false;
        foreach (ZabbixHost _ in await Client.Hosts.ListAsync(get with { Output = s_hostIdField }, cancellationToken).ConfigureAwait(false))
            return true;
        return false;
    }

    /// <summary>
    /// The <c>host.get</c> that finds the selection's host, in its host group when it has one. A group reached by id is sent as
    /// its id; a group reached by name is read for its ids first, since <c>host.get</c> takes a group's ids and never its name.
    /// <see langword="null"/> when no group has that name, so no host is in it.
    /// </summary>
    internal async Task<ZabbixHostGetParameters?> HostGetAsync(CancellationToken cancellationToken)
    {
        if (Selection.Group is null) return Selection.ToHostGet(groupIds: null);
        IReadOnlyList<ZabbixHostGroupId> groups = await GroupIdsAsync(cancellationToken).ConfigureAwait(false);
        return groups.Count == 0 ? null : Selection.ToHostGet(groups);
    }

    /// <summary>The ids of the selection's group, by its name or its id: empty when there is none.</summary>
    internal async Task<IReadOnlyList<ZabbixHostGroupId>> GroupIdsAsync(CancellationToken cancellationToken)
    {
        ZabbixHostGroup? group = ZabbixLookup.Single(await Client.HostGroups.ListAsync(Selection.ToGroupGet() with { Output = s_groupIdField, Limit = 2 }, cancellationToken).ConfigureAwait(false));
        return group?.GroupId is { } id ? [id] : [];
    }

    /// <summary>The latest value of every item beneath this resource (<c>item.get</c> with <c>lastvalue</c>); an item with no value in the server's history period (24 hours unless set otherwise) yields nothing. <see cref="ZabbixItemResource.FindLastAsync"/> reads one item's older value from its history.</summary>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>Each collected item's last value, stamped with its host.</returns>
    /// <exception cref="ZabbixNotFoundException">This resource's host, group or item does not exist, or its host is not in the host group it was reached through.</exception>
    public virtual async IAsyncEnumerable<ZabbixValue> EnumerateLastValuesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var keys = new ZabbixItemKeyReport(Logger);
        await foreach (ZabbixItem item in EnumerateItemsAsync(cancellationToken).ConfigureAwait(false))
            if (ToValue(item, keys) is { } value) yield return value;
    }

    /// <summary>The history of every item beneath this resource from an instant until now; see <see cref="EnumerateHistoryAsync(DateTimeOffset, DateTimeOffset?, CancellationToken)"/>.</summary>
    /// <param name="from">The start, inclusive.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The values collected since <paramref name="from"/>, in clock order across every item beneath this resource.</returns>
    /// <exception cref="ZabbixNotFoundException">This resource's host, group or item does not exist, or its host is not in the host group it was reached through.</exception>
    /// <exception cref="InvalidDataException">The reply carries a row without a value, or a row of an item that wasn't asked for.</exception>
    public IAsyncEnumerable<ZabbixValue> EnumerateHistoryAsync(DateTimeOffset from, CancellationToken cancellationToken = default) => EnumerateHistoryAsync(from, null, cancellationToken);

    /// <summary>The history of every item beneath this resource over the last <paramref name="window"/>, until now; see <see cref="EnumerateHistoryAsync(DateTimeOffset, DateTimeOffset?, CancellationToken)"/>.</summary>
    /// <param name="window">How far back to read, from now on the client's <see cref="TimeProvider"/>.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The values collected in the window, in clock order across every item beneath this resource.</returns>
    /// <exception cref="ZabbixNotFoundException">This resource's host, group or item does not exist, or its host is not in the host group it was reached through.</exception>
    /// <exception cref="InvalidDataException">The reply carries a row without a value, or a row of an item that wasn't asked for.</exception>
    public IAsyncEnumerable<ZabbixValue> EnumerateHistoryAsync(TimeSpan window, CancellationToken cancellationToken = default) => EnumerateHistoryAsync(Client.Time.GetUtcNow() - window, null, cancellationToken);

    /// <summary>
    /// The history of every item beneath this resource between two instants, in clock order across every item and value type
    /// (<c>history.get</c>, paged; a second that fills a page is read whole, so nothing is truncated).
    /// </summary>
    /// <param name="from">The start, inclusive.</param>
    /// <param name="to">The end, inclusive; now when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The values collected in the window, in clock order across every item beneath this resource.</returns>
    /// <remarks>
    /// One <c>history.get</c> cursor per value type the items have, merged into one time line in clock order; each cursor
    /// reads a saturated second whole, so nothing is truncated. Rows outside <c>[from, to]</c> to the nanosecond are
    /// left out (the API's bounds are whole seconds).
    /// </remarks>
    /// <exception cref="ZabbixNotFoundException">This resource's host, group or item does not exist, or its host is not in the host group it was reached through.</exception>
    /// <exception cref="InvalidDataException">The reply carries a row without a value, or a row of an item that wasn't asked for.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
        Justification = "The window is from and to, as the history.get parameters' TimeFrom and TimeTo are; a Visual Basic caller writes [to].")]
    public virtual async IAsyncEnumerable<ZabbixValue> EnumerateHistoryAsync(DateTimeOffset from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var keys = new ZabbixItemKeyReport(Logger);
        Dictionary<ZabbixItemId, (string HostName, ZabbixItemKey Key, ZabbixItemValueType Type)> items = [];
        await foreach (ZabbixItem item in EnumerateItemsAsync(cancellationToken).ConfigureAwait(false))
            if (item is { ItemId: { } id, ValueType: { } type, HostName: { } host } && keys.TryRead(item, out ZabbixItemKey key)) items[id] = (host, key, type);

        ZabbixClock start = from;
        ZabbixClock? end = to is { } t ? t : null;
        await foreach (ZabbixValue value in ReadHistoryAsync(items, start.Seconds, end?.Seconds, cancellationToken).ConfigureAwait(false))
            if (value.Instant >= start && (end is not { } last || value.Instant <= last)) yield return value;
    }

    /// <summary>The history of <paramref name="items"/> from second <paramref name="from"/>, one cursor per value type, merged in clock order.</summary>
    internal IAsyncEnumerable<ZabbixValue> ReadHistoryAsync(IReadOnlyDictionary<ZabbixItemId, (string HostName, ZabbixItemKey Key, ZabbixItemValueType Type)> items, long from, long? to, CancellationToken cancellationToken)
    {
        ILogger logger = Logger;
        List<IAsyncEnumerable<ZabbixValue>> cursors = [.. items
            .GroupBy(item => item.Value.Type)
            .OrderBy(group => group.Key)
            .Select(group => ZabbixHistoryRead.ReadAsync(Client, logger, group.Key, [.. group.Select(item => item.Key)], from, to, cancellationToken)
                .Select(row => ToValue(items, row)))];
        return ZabbixHistoryRead.MergeAsync(cursors, static value => value.Instant, cancellationToken);

        // A row for an item that was not asked about, or with no value, is not history.get's answer to this read: the
        // reply is the server's fault (invalid_response), never a KeyNotFoundException or an empty value read as data.
        static ZabbixValue ToValue(IReadOnlyDictionary<ZabbixItemId, (string HostName, ZabbixItemKey Key, ZabbixItemValueType Type)> items, (ZabbixHistoryRecord Record, ZabbixClock Clock) row)
            => row.Record.ItemId is { } id && items.TryGetValue(id, out (string HostName, ZabbixItemKey Key, ZabbixItemValueType Type) item)
                ? new(item.HostName, item.Key, row.Record.Value ?? throw new InvalidDataException($"The history.get reply carries a row of item {id} without a value."), row.Clock)
                : throw new InvalidDataException($"The history.get reply carries a row of item {row.Record.ItemId?.ToString(CultureInfo.InvariantCulture) ?? "(none)"}, which was not asked for.");
    }

    /// <summary>The hourly trends of every numeric item beneath this resource from an instant until now; see <see cref="EnumerateTrendsAsync(DateTimeOffset, DateTimeOffset?, CancellationToken)"/>.</summary>
    /// <param name="from">The start: the first hour is the one that starts then or next.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The hours since <paramref name="from"/>, in clock order across every item beneath this resource.</returns>
    /// <exception cref="ZabbixNotFoundException">This resource's host, group or item does not exist, or its host is not in the host group it was reached through.</exception>
    /// <exception cref="InvalidDataException">The reply carries an incomplete row, or a row of an item that wasn't asked for.</exception>
    public IAsyncEnumerable<ZabbixTrend> EnumerateTrendsAsync(DateTimeOffset from, CancellationToken cancellationToken = default) => EnumerateTrendsAsync(from, null, cancellationToken);

    /// <summary>The hourly trends of every numeric item beneath this resource over the last <paramref name="window"/>, until now; see <see cref="EnumerateTrendsAsync(DateTimeOffset, DateTimeOffset?, CancellationToken)"/>.</summary>
    /// <param name="window">How far back to read, from now on the client's <see cref="TimeProvider"/>.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The hours that started in the window, in clock order across every item beneath this resource.</returns>
    /// <exception cref="ZabbixNotFoundException">This resource's host, group or item does not exist, or its host is not in the host group it was reached through.</exception>
    /// <exception cref="InvalidDataException">The reply carries an incomplete row, or a row of an item that wasn't asked for.</exception>
    public IAsyncEnumerable<ZabbixTrend> EnumerateTrendsAsync(TimeSpan window, CancellationToken cancellationToken = default) => EnumerateTrendsAsync(Client.Time.GetUtcNow() - window, null, cancellationToken);

    /// <summary>
    /// The hourly trends of every numeric item beneath this resource, of the hours that start between two instants, in clock
    /// order across every item (<c>trend.get</c>, read a stretch of time after another).
    /// </summary>
    /// <param name="from">The start, inclusive.</param>
    /// <param name="to">The end, inclusive; now when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A cancellation token, which reaches the socket.</param>
    /// <returns>The hours in the window, in clock order across every item beneath this resource, and by item within an hour.</returns>
    /// <remarks>
    /// Only items whose type of information is numeric have trends, so the others are left out, as is an item that keeps
    /// none. The server writes an hour's trend once the hour is over, so the hour under way isn't there. Prefer this to
    /// <see cref="EnumerateHistoryAsync(DateTimeOffset, DateTimeOffset?, CancellationToken)"/> for weeks and months: it reads one
    /// row an hour, and trends are kept after the history is gone.
    /// </remarks>
    /// <exception cref="ZabbixNotFoundException">This resource's host, group or item does not exist, or its host is not in the host group it was reached through.</exception>
    /// <exception cref="InvalidDataException">The reply carries an incomplete row, or a row of an item that wasn't asked for.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
        Justification = "The window is from and to, as the trend.get parameters' TimeFrom and TimeTo are; a Visual Basic caller writes [to].")]
    public virtual async IAsyncEnumerable<ZabbixTrend> EnumerateTrendsAsync(DateTimeOffset from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var keys = new ZabbixItemKeyReport(Logger);
        Dictionary<ZabbixItemId, (string HostName, ZabbixItemKey Key)> items = [];
        await foreach (ZabbixItem item in EnumerateItemsAsync(cancellationToken).ConfigureAwait(false))
            if (item is { ItemId: { } id, ValueType: ZabbixItemValueType.Float or ZabbixItemValueType.Unsigned, HostName: { } host } && keys.TryRead(item, out ZabbixItemKey key)) items[id] = (host, key);
        if (items.Count == 0) yield break;

        await foreach (ZabbixTrendRecord row in ZabbixTrendRead.ReadAsync(Client, [.. items.Keys], from, to ?? Client.Time.GetUtcNow(), cancellationToken).ConfigureAwait(false))
        {
            // A row for an item that was not asked about, or without its numbers, is the server's fault, never data.
            if (row is not { ItemId: { } id, Clock: { } hour, ValueCount: { } count, ValueMin: { } minimum, ValueAverage: { } average, ValueMax: { } maximum } || !items.TryGetValue(id, out (string HostName, ZabbixItemKey Key) item))
                throw new InvalidDataException($"The trend.get reply carries a row of item {row.ItemId?.ToString(CultureInfo.InvariantCulture) ?? "(none)"} that was not asked for or is incomplete.");
            yield return new() { HostName = item.HostName, Key = item.Key, Hour = hour, Count = count, Minimum = minimum, Average = average, Maximum = maximum };
        }
    }

    /// <summary>Observes this resource under <paramref name="plan"/>: the watcher reads what the resource's items collected since its last read, on its own heartbeat from construction (or from its first reader, when the plan says <see cref="ZabbixWatchPlan.StartsOnFirstReader"/>), whether or not anyone is reading, and yields every value in clock order.</summary>
    /// <param name="plan">How often, and how a reader is buffered.</param>
    /// <returns>The running watcher.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="plan"/>'s <see cref="ZabbixWatchPlan.FullMode"/> is <see cref="System.Threading.Channels.BoundedChannelFullMode.Wait"/>: a reader can't hold up the poll.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A time, a limit or the full mode of <paramref name="plan"/> is out of its range.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public virtual ZabbixWatcher Watch(ZabbixWatchPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new ZabbixPollingWatcher(this, plan, Logger);                                      // the tree logs under ZabbixResource, its public type
    }

    internal static ZabbixValue? ToValue(ZabbixItem item, ZabbixItemKeyReport keys)
        => item is { LastClockExact: { Seconds: > 0 } collected, LastValue: { } value, HostName: { } host } && keys.TryRead(item, out ZabbixItemKey key)
            ? new ZabbixValue(host, key, value, collected)
            : null;
}
