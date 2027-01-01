// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix.DotNet;

/// <summary>
/// A diagnostics port answered with an error, or with something that isn't the protocol (<c>ipc-protocol.md</c>, "Errors"):
/// a failure of the conversation with a process, so an <see cref="IOException"/>.
/// </summary>
internal sealed class ZabbixDotNetIpcException : IOException
{
    /// <summary>A failure with no message of its own.</summary>
    public ZabbixDotNetIpcException()
    {
    }

    /// <summary>A failure the message describes.</summary>
    /// <param name="message">What went wrong.</param>
    public ZabbixDotNetIpcException(string message) : base(message)
    {
    }

    /// <summary>A failure the message describes, caused by another.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The cause.</param>
    public ZabbixDotNetIpcException(string message, Exception innerException) : base(message, innerException)
    {
    }

    /// <summary>The runtime's error reply: its <c>HRESULT</c>, which <see cref="Exception.HResult"/> carries.</summary>
    /// <param name="error">The <c>HRESULT</c> the reply's payload held.</param>
    public ZabbixDotNetIpcException(int error)
        : base(string.Create(CultureInfo.InvariantCulture, $"The diagnostics port answered with error 0x{error:X8}.")) => HResult = error;

    /// <summary>Whether the runtime didn't know the command: <c>DS_IPC_E_UNKNOWN_COMMAND</c>, 0x80131385.</summary>
    public bool IsUnknownCommand => HResult == ZabbixDotNetIpcClient.UnknownCommand;

    /// <summary>
    /// The process at the other end of the port's socket, when it isn't the process the port's name gives; <see langword="null"/>
    /// for every other failure.
    /// </summary>
    public int? PeerProcessId { get; private init; }

    /// <summary>A port another process holds, its socket's peer or its pipe's server: no command reached it.</summary>
    /// <param name="address">The socket's path, or the pipe's name.</param>
    /// <param name="processId">The process its name gives.</param>
    /// <param name="peerProcessId">The process behind it: a socket's peer as the agent's PID namespace sees it, or a pipe's server.</param>
    /// <returns>The failure.</returns>
    public static ZabbixDotNetIpcException HeldByAnother(string address, int processId, int peerProcessId)
        => new(string.Create(CultureInfo.InvariantCulture, $"The diagnostics port {address} is named for process {processId}, and process {peerProcessId} holds it.")) { PeerProcessId = peerProcessId };
}
