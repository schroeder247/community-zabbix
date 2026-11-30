// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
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
}
