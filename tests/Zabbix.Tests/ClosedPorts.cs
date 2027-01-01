// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;

namespace Community.Zabbix.Tests;

/// <summary>Loopback ports that refuse a connection for as long as the test process runs.</summary>
internal static class ClosedPorts
{
    // Each port is the near end of a connection that stays open: nothing listens on it, so a connection to it is refused, and
    // no test that runs at the same time can be given it, as it could one that was bound, read and released. A socket that is
    // only bound does the same on Linux and Windows, but macOS leaves a connection to its port unanswered until it times out.
    private static readonly List<Socket> s_held = [];
    private static readonly Socket s_far = Listen();

    /// <summary>A port of its own on 127.0.0.1 that nothing listens on.</summary>
    public static int Next()
    {
        lock (s_held)
        {
            var near = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            s_held.Add(near);
            near.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            near.Connect(s_far.LocalEndPoint!);
            s_held.Add(s_far.Accept());
            return ((IPEndPoint)near.LocalEndPoint!).Port;
        }
    }

    private static Socket Listen()
    {
        var far = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        far.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        far.Listen();
        return far;
    }
}
