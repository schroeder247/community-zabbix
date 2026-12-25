// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Community.Zabbix.Tests;

/// <summary>Loopback ports that refuse a connection for as long as the test process runs.</summary>
internal static class ClosedPorts
{
    // Bound and never listening: a connection is refused, and no test that runs at the same time can be given the port, as it
    // could one that was bound, read and released.
    private static readonly ConcurrentBag<Socket> s_held = [];

    /// <summary>A port of its own on 127.0.0.1 that nothing listens on.</summary>
    public static int Next()
    {
        var held = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        held.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        s_held.Add(held);
        return ((IPEndPoint)held.LocalEndPoint!).Port;
    }
}
