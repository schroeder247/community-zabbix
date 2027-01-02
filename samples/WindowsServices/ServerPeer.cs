// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;

namespace WindowsServices;

/// <summary>
/// The one peer that may poll the agent: the Zabbix server or proxy that ZABBIX_SERVER names.
/// </summary>
internal static class ServerPeer
{
    /// <summary>
    /// Lets <paramref name="server"/> poll the agent: an address through
    /// <c>AllowPeer(IPAddress)</c>, since <c>AllowPeer(string)</c> takes only a DNS name, and a
    /// name through that. Without a server, only this machine may.
    /// </summary>
    /// <param name="builder">The agent's builder.</param>
    /// <param name="server">The server's or proxy's address or DNS name: <c>10.0.0.10</c> or
    /// <c>zbx-server-01</c>.</param>
    /// <returns>The builder.</returns>
    public static ZabbixPassiveAgentBuilder AllowServer(
        this ZabbixPassiveAgentBuilder builder,
        string? server)
    {
        if (server is null)
            return builder.AllowPeer(IPAddress.Loopback);
        return IPAddress.TryParse(server, out IPAddress? address)
            ? builder.AllowPeer(address)
            : builder.AllowPeer(server);
    }
}
