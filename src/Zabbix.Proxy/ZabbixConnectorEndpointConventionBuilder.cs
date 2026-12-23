// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.AspNetCore.Builder;

namespace Community.Zabbix;

/// <summary>
/// Represents the endpoint <c>MapZabbixConnector</c> mapped, for the application's own conventions: authorization, rate
/// limiting, a name. Each convention goes to the endpoint the route builder made.
/// </summary>
public sealed class ZabbixConnectorEndpointConventionBuilder : IEndpointConventionBuilder
{
    private readonly IEndpointConventionBuilder _endpoint;

    internal ZabbixConnectorEndpointConventionBuilder(IEndpointConventionBuilder endpoint) => _endpoint = endpoint;

    /// <summary>Adds a convention to the endpoint.</summary>
    /// <param name="convention">The convention.</param>
    /// <exception cref="ArgumentNullException"><paramref name="convention"/> is <see langword="null"/>.</exception>
    public void Add(Action<EndpointBuilder> convention)
    {
        ArgumentNullException.ThrowIfNull(convention);
        _endpoint.Add(convention);
    }

    /// <summary>Adds a convention that runs after every other convention of the endpoint.</summary>
    /// <param name="finallyConvention">The convention.</param>
    /// <exception cref="ArgumentNullException"><paramref name="finallyConvention"/> is <see langword="null"/>.</exception>
    public void Finally(Action<EndpointBuilder> finallyConvention)
    {
        ArgumentNullException.ThrowIfNull(finallyConvention);
        _endpoint.Finally(finallyConvention);
    }
}
