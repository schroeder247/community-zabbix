// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;

namespace Community.Zabbix;

/// <summary>
/// The name an agent on this machine answers and registers by when it is given none, as Zabbix's own agent does: its
/// <c>Hostname</c> defaults to <c>HostnameItem</c>, <c>system.hostname</c>, which is the whole host name on Linux and macOS
/// (<c>gethostname</c>, uname's nodename: <c>web01.example.com</c>) and the NetBIOS name on Windows.
/// <see cref="Environment.MachineName"/> keeps only the part before the first dot on Linux and macOS, so a host whose name
/// has one would register under another name than Zabbix's agent on the same machine.
/// </summary>
internal static class ZabbixLocalHost
{
    /// <summary>The machine's host name: the whole name on Linux and macOS, the NetBIOS name on Windows.</summary>
    public static string Name => OperatingSystem.IsWindows() ? Environment.MachineName : Dns.GetHostName();
}
