// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix.DotNet;

/// <summary>
/// One runtime's diagnostics port, as a scan found it: a Unix domain socket in the temporary directory, named
/// <c>dotnet-diagnostic-{pid}-{key}-socket</c>, or a Windows named pipe, <c>dotnet-diagnostic-{pid}</c>
/// (<c>ipc-protocol.md</c>, "Naming and Location Conventions"). The agent connects to exactly this address, never to one it
/// resolves from the process id, so a dsrouter endpoint is never chosen for a process.
/// </summary>
/// <param name="ProcessId">The process id in the name, which is the process's id in its own PID namespace.</param>
/// <param name="Address">The socket's full path, or the pipe's name without <c>\\.\pipe\</c>.</param>
/// <param name="Key">The socket's disambiguation key: the process's start, in jiffies since boot on Linux, in seconds since the Unix epoch on macOS; <see langword="null"/> for a pipe.</param>
/// <param name="Created">When the port appeared: the socket file's write time, or the process's start for a pipe; <see langword="null"/> when it can't be read.</param>
/// <param name="IsPipe">Whether the port is a Windows named pipe.</param>
internal sealed record ZabbixDotNetEndpoint(int ProcessId, string Address, ulong? Key, DateTimeOffset? Created, bool IsPipe)
{
    /// <summary>
    /// What tells one runtime instance's port from another's: a socket's path holds the process's start, so it is the path;
    /// a pipe's name is the process id alone, so it is the name and the process's start, and a reused process id is another
    /// port.
    /// </summary>
    public string Identity => IsPipe ? string.Create(CultureInfo.InvariantCulture, $"{Address}@{Created?.UtcTicks}") : Address;
}
