// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>One item selected by id or by its key on a host. Its history and watch use the same selection.</summary>
public class ZabbixItemResource : ZabbixResource
{
    /// <summary>Initializes an item resource for mocking.</summary>
    protected ZabbixItemResource()
    {
    }

    internal ZabbixItemResource(ZabbixClient client, ZabbixSelection selection) : base(client, selection)
    {
    }

    /// <summary>The id used to open the item, or <see langword="null"/> when selected by host and key.</summary>
    public virtual ZabbixItemId? Id => Selection.ItemId;

    /// <summary>What <c>item.get</c> says about the item now, with its latest value.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The item, as <c>item.get</c> returns it.</returns>
    /// <exception cref="ZabbixNotFoundException">The host, or the item, does not exist.</exception>
    public virtual async Task<ZabbixItem> GetAsync(CancellationToken cancellationToken = default)
    {
        if (Id is { } id) return await Client.Items.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (await FindAsync(cancellationToken).ConfigureAwait(false) is { } item) return item;
        await ThrowIfAbsentAsync(cancellationToken).ConfigureAwait(false);
        throw Absent();
    }

    /// <summary>What <c>item.get</c> says about the item now, if there is one.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The item, or <see langword="null"/> when the host, or the item, does not exist.</returns>
    public virtual async Task<ZabbixItem?> FindAsync(CancellationToken cancellationToken = default)
        => Id is { } id
            ? await Client.Items.FindAsync(id, cancellationToken).ConfigureAwait(false)
            : ZabbixLookup.Single(await ReadItemsAsync(cancellationToken).ConfigureAwait(false));

    private ZabbixItemKey SelectedKey => Selection.Key ?? throw new InvalidOperationException("An item selected by host requires a key.");

    private ZabbixNotFoundException Absent() => Id is { } id
        ? ZabbixNotFoundException.ForId("item", id.Value)
        : ZabbixNotFoundException.NoItem(Selection.HostText, SelectedKey);

    private async Task<ZabbixItemId> IdAsync(CancellationToken cancellationToken)
        => Id ?? (await GetAsync(cancellationToken).ConfigureAwait(false)).ItemId ?? throw Absent();

    /// <summary>
    /// Changes the item: uses its id, names it in an <c>item.update</c> request, and lets <paramref name="configure"/> set
    /// the fields to change. What it leaves unset isn't sent, so the server keeps it.
    /// </summary>
    /// <param name="configure">Sets the fields to change: <c>i =&gt; i.Status = ZabbixItemStatus.Disabled</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the server has changed the item.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixNotFoundException">The host, or the item, does not exist.</exception>
    public virtual Task UpdateAsync(Action<ZabbixItemUpdateRequest> configure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return UpdateCoreAsync(configure, cancellationToken);
    }

    private async Task UpdateCoreAsync(Action<ZabbixItemUpdateRequest> configure, CancellationToken cancellationToken)
    {
        var request = new ZabbixItemUpdateRequest(await IdAsync(cancellationToken).ConfigureAwait(false));
        configure(request);
        await Client.Items.UpdateAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes the item: uses its id, then names it in an <c>item.delete</c> request; reached through a host group, only
    /// while its host is in the group.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the server has deleted it.</returns>
    /// <exception cref="ZabbixNotFoundException">The host, or the item, does not exist. Nothing is deleted.</exception>
    public virtual async Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        await Client.Items.DeleteAsync(await IdAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The item's last value: <c>lastvalue</c>, or the newest row of its history when that is older than the server's history period.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ZabbixNotFoundException">The host, or the item, does not exist, or the item has no value in its history.</exception>
    /// <remarks><inheritdoc cref="FindLastAsync" path="/remarks"/></remarks>
    public virtual async Task<ZabbixValue> GetLastAsync(CancellationToken cancellationToken = default)
        => await FindLastAsync(cancellationToken).ConfigureAwait(false) ?? throw (Id is { } id
            ? ZabbixNotFoundException.NoValue(id)
            : ZabbixNotFoundException.NoValue(Selection.HostText, SelectedKey));

    /// <summary>
    /// The item's last value, or <see langword="null"/> when the item exists and its history holds no value: it has never
    /// collected, or the housekeeper removed what it collected. An item that does not exist is not a missing value, so it throws.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value, or <see langword="null"/> when the item's history holds none.</returns>
    /// <exception cref="ZabbixNotFoundException">The host, or the item, does not exist.</exception>
    /// <remarks>
    /// <c>item.get</c> fills <c>lastvalue</c> only from the history of the frontend's history period (24 hours unless the
    /// server is set otherwise), so an item polled once a day, or on a host that has been down longer, answers none there.
    /// Then one <c>history.get</c> reads the item's newest row (one row, newest first, which the server reads in growing
    /// time windows): one call when the value is recent, two when it is older.
    /// </remarks>
    public virtual async Task<ZabbixValue?> FindLastAsync(CancellationToken cancellationToken = default)
    {
        var keys = new ZabbixItemKeyReport(Logger);
        await foreach (ZabbixItem item in EnumerateItemsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (ToValue(item, keys) is { } value) return value;
            // a value in the window but a key or host the reply left unreadable is no reason to read history
            if (item.LastClockExact is { Seconds: > 0 } || item is not { ItemId: { } id, ValueType: { } type, HostName: { } host } || !keys.TryRead(item, out ZabbixItemKey key)) return null;
            return await ZabbixHistoryRead.NewestAsync(Client, Logger, type, id, cancellationToken).ConfigureAwait(false) is ({ Value: { } newest }, var clock)
                ? new ZabbixValue(host, key, newest, clock)
                : null;
        }
        return null;
    }
}
