// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

internal sealed class ZabbixWireClientFactory(IServiceProvider provider) : IZabbixWireClientFactory
{
    public ZabbixWireClient CreateClient(string name)
        => TryCreateClient(name, out ZabbixWireClient? client) ? client : throw new KeyNotFoundException($"No wire client is registered as '{name}'.");

    public bool TryCreateClient(string name, [NotNullWhen(true)] out ZabbixWireClient? client)
    {
        ArgumentNullException.ThrowIfNull(name);
        client = provider.GetKeyedService<ZabbixWireClient>(name);
        return client is not null;
    }
}
