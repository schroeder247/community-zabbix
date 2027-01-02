// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Represents a host's items, <c>host.Items</c>: reach one by its key, <c>host.Items.ByKey("system.uptime")</c>, at no cost, or
/// enumerate them (one page at a time). A typed read takes its key on the host,
/// <c>host.GetLastAsync(ZabbixItemKeys.Cpu.Load())</c>.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "It is a collection, read from the server as it is enumerated: IAsyncEnumerable<T>, which the rule does not count as one. Azure.ResourceManager names its own this way.")]
public class ZabbixItemCollection : IAsyncEnumerable<ZabbixHostItemResource>
{
    // Null only in a collection built for mocking, whose members are overridden.
    private readonly ZabbixHostResource? _host;

    /// <summary>Initializes a collection for mocking; every member of a collection built this way is to be overridden.</summary>
    protected ZabbixItemCollection()
    {
    }

    internal ZabbixItemCollection(ZabbixHostResource host) => _host = host;

    private ZabbixHostResource Host => _host ?? throw new InvalidOperationException("The collection was built for mocking, and this member is not overridden.");

    /// <summary>Gets one item of the host, by its key's text: <c>Items.ByKey("system.cpu.load[all,avg1]")</c>. No call is made until it's asked.</summary>
    /// <param name="key">The item's key, as Zabbix writes it.</param>
    /// <returns>The item's resource.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="key"/> isn't an item key.</exception>
    public virtual ZabbixHostItemResource ByKey(string key) => ByKey(ZabbixItemKey.Parse(key));

    /// <summary>Gets one item of the host, by its key: <c>Items.ByKey(ZabbixItemKeys.Cpu.Load())</c>. No call is made until it's asked.</summary>
    /// <param name="key">The item's key.</param>
    /// <returns>The item's resource.</returns>
    public virtual ZabbixHostItemResource ByKey(ZabbixItemKey key)
    {
        ZabbixHostResource host = Host;
        host.Client.ThrowIfDisposed();
        return new ZabbixHostItemResource(host.Client, host.Selection with { Key = key }, host);
    }

    /// <summary>
    /// <c>item.create</c> for <paramref name="key"/> on this host (writes): reads the host's id once, by the name or the id
    /// the resource was reached by, then creates the item as <see cref="ZabbixItemClient.CreateAsync{T}(ZabbixHostId, ZabbixItemKey{T}, ZabbixItemType, CancellationToken)"/>
    /// does: its key and name are the key's text, and its value type follows <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">The type of the item's values.</typeparam>
    /// <param name="key">The item's typed key.</param>
    /// <param name="type">The kind of check that collects the item's values: <see cref="ZabbixItemType.Trapper"/> for one an application sends.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The id of the item the call created.</returns>
    /// <exception cref="ArgumentException"><paramref name="key"/> is the default value.</exception>
    /// <exception cref="ZabbixNotFoundException">The host does not exist, or is not in the host group the resource was reached through; nothing is created.</exception>
    /// <exception cref="ZabbixApiException">The server refused the read or the create.</exception>
    /// <example>
    /// <code language="csharp">
    /// ZabbixItemId itemId = await zabbix.Hosts.ByName("web-01")
    ///     .Items.CreateAsync(new ZabbixItemKey&lt;double&gt;("app.orders.rate"), ZabbixItemType.Trapper);
    /// </code>
    /// </example>
    public virtual Task<ZabbixItemId> CreateAsync<T>(ZabbixItemKey<T> key, ZabbixItemType type, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
    {
        if (key.Key == default) throw new ArgumentException("The key is the default value, which names no item: declare it with new ZabbixItemKey<T>(\"name\").", nameof(key));
        return CreateCoreAsync(hostId => Host.Client.Items.CreateAsync(hostId, key, type, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// <c>item.create</c> for <paramref name="key"/> on this host, with the fields <paramref name="configure"/> sets (writes):
    /// reads the host's id once, then creates the item as
    /// <see cref="ZabbixItemClient.CreateAsync{T}(ZabbixHostId, ZabbixItemKey{T}, ZabbixItemType, Action{ZabbixItemCreateRequest}, CancellationToken)"/> does.
    /// </summary>
    /// <typeparam name="T">The type of the item's values.</typeparam>
    /// <param name="key">The item's typed key.</param>
    /// <param name="type">The kind of check that collects the item's values.</param>
    /// <param name="configure">Sets the item's other fields: <c>i =&gt; i.Name = "Pending orders"</c>.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The id of the item the call created.</returns>
    /// <exception cref="ArgumentException"><paramref name="key"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixNotFoundException">The host does not exist, or is not in the host group the resource was reached through; nothing is created.</exception>
    /// <exception cref="ZabbixApiException">The server refused the read or the create.</exception>
    public virtual Task<ZabbixItemId> CreateAsync<T>(ZabbixItemKey<T> key, ZabbixItemType type, Action<ZabbixItemCreateRequest> configure, CancellationToken cancellationToken = default)
        where T : ISpanParsable<T>
    {
        if (key.Key == default) throw new ArgumentException("The key is the default value, which names no item: declare it with new ZabbixItemKey<T>(\"name\").", nameof(key));
        ArgumentNullException.ThrowIfNull(configure);
        return CreateCoreAsync(hostId => Host.Client.Items.CreateAsync(hostId, key, type, configure, cancellationToken), cancellationToken);
    }

    // The host's id first, so a missing host throws before anything is written.
    private async Task<ZabbixItemId> CreateCoreAsync(Func<ZabbixHostId, Task<ZabbixItemId>> create, CancellationToken cancellationToken)
    {
        ZabbixHostResource host = Host;
        host.Client.ThrowIfDisposed();
        return await create(await host.IdAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <exception cref="ZabbixNotFoundException">The host does not exist.</exception>
    public virtual async IAsyncEnumerator<ZabbixHostItemResource> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        ZabbixHostResource host = Host;
        var keys = new ZabbixItemKeyReport(host.Logger);
        await foreach (ZabbixItem item in host.EnumerateItemsAsync(cancellationToken).ConfigureAwait(false))
            if (keys.TryRead(item, out ZabbixItemKey key)) yield return new ZabbixHostItemResource(host.Client, host.Selection with { Key = key }, host);
    }
}
