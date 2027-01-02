// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public partial class ZabbixHostClient
{
    /// <summary>Sets the client the resources read through.</summary>
    internal ZabbixClient? Owner { get; set; }

    /// <summary>Gets one host, by technical name: <c>zabbix.Hosts.ByName("web-01")</c>. No call is made until it's asked.</summary>
    /// <param name="name">The host's technical name.</param>
    /// <returns>The host's resource, the one its id reaches too.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    public virtual ZabbixHostResource ByName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new ZabbixHostResource(Root, new ZabbixSelection(Host: name));
    }

    /// <summary>Gets one host, by its id: <c>zabbix.Hosts.ById(10084)</c>. No call is made until it's asked.</summary>
    /// <param name="id">The host's id.</param>
    /// <returns>The host's resource, the one its technical name reaches too.</returns>
    public virtual ZabbixHostResource ById(ZabbixHostId id) => new(Root, new ZabbixSelection(HostId: id));

    /// <summary>Reads a host by id with selected fields and related objects.</summary>
    /// <param name="id">The host's id.</param>
    /// <param name="configure">Selects the fields and related objects.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The matching host.</returns>
    /// <exception cref="ZabbixNotFoundException">No matching host is visible.</exception>
    public virtual Task<ZabbixHost> GetAsync(ZabbixHostId id, Action<ZabbixHostReadOptions> configure, CancellationToken cancellationToken = default)
        => ById(id).GetAsync(configure, cancellationToken);

    /// <summary>Reads a host by id with selected fields and related objects.</summary>
    /// <param name="id">The host's id.</param>
    /// <param name="configure">Selects the fields and related objects.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The matching host, or <see langword="null"/> if none is visible.</returns>
    public virtual Task<ZabbixHost?> FindAsync(ZabbixHostId id, Action<ZabbixHostReadOptions> configure, CancellationToken cancellationToken = default)
        => ById(id).FindAsync(configure, cancellationToken);

    /// <summary>Reads a host by technical name with selected fields and related objects.</summary>
    /// <param name="name">The host's technical name.</param>
    /// <param name="configure">Selects the fields and related objects.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The matching host.</returns>
    /// <exception cref="ZabbixNotFoundException">No matching host is visible.</exception>
    public virtual Task<ZabbixHost> GetByNameAsync(string name, Action<ZabbixHostReadOptions> configure, CancellationToken cancellationToken = default)
        => ByName(name).GetAsync(configure, cancellationToken);

    /// <summary>Reads a host by technical name with selected fields and related objects.</summary>
    /// <param name="name">The host's technical name.</param>
    /// <param name="configure">Selects the fields and related objects.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The matching host, or <see langword="null"/> if none is visible.</returns>
    public virtual Task<ZabbixHost?> FindByNameAsync(string name, Action<ZabbixHostReadOptions> configure, CancellationToken cancellationToken = default)
        => ByName(name).FindAsync(configure, cancellationToken);

    // The client the resources read through, which a client built for mocking hasn't got.
    private ZabbixClient Root
    {
        get
        {
            ZabbixClient owner = Owner ?? throw new InvalidOperationException("The client was built for mocking, and this member is not overridden.");
            owner.ThrowIfDisposed();
            return owner;
        }
    }
}
