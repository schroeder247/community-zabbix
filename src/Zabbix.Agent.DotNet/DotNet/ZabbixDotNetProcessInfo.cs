// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix.DotNet;

/// <summary>
/// What a runtime says of its process in answer to ProcessInfo2 or ProcessInfo3 (<c>ipc-protocol.md</c>, "ProcessInfo2",
/// "ProcessInfo3"): the process id in its own PID namespace, the runtime instance's cookie, the command line, the operating
/// system and architecture, the entry assembly's name, and the runtime's product version.
/// </summary>
/// <param name="ProcessId">The process id in the process's own PID namespace.</param>
/// <param name="RuntimeCookie">The runtime instance's cookie, unique across PID namespaces.</param>
/// <param name="CommandLine">The command line: on Unix the full path of <c>argv[0]</c> and the arguments, separated by spaces.</param>
/// <param name="OperatingSystem"><c>Linux</c>, <c>macOS</c>, <c>Windows</c> or <c>Unknown</c>.</param>
/// <param name="Architecture"><c>x64</c>, <c>x86</c>, <c>arm64</c>, <c>arm32</c> or <c>Unknown</c>.</param>
/// <param name="EntryAssembly">The entry assembly's name, empty until the runtime has loaded it.</param>
/// <param name="ProductVersion">The runtime's product version, SemVer with its pre-release label and build metadata: <c>10.0.0-rc.2.25502.107+abc</c>.</param>
/// <param name="RuntimeIdentifier">The runtime identifier ProcessInfo3 adds from its version 1; <see langword="null"/> otherwise.</param>
internal sealed record ZabbixDotNetProcessInfo(long ProcessId, Guid RuntimeCookie, string CommandLine, string OperatingSystem, string Architecture,
    string EntryAssembly, string ProductVersion, string? RuntimeIdentifier)
{
    /// <summary>
    /// The runtime's version as <c>{#DOTNET.RUNTIME}</c> gives it: the product version without its build metadata, as
    /// dotnet-counters reads it (<c>8.0.11</c>, <c>10.0.0-rc.2.25502.107</c>).
    /// </summary>
    public string RuntimeVersion
    {
        get
        {
            int metadata = ProductVersion.IndexOf('+', StringComparison.Ordinal);
            return metadata < 0 ? ProductVersion : ProductVersion[..metadata];
        }
    }

    /// <summary>The runtime's major version, which chooses the session's plan; 0 when the version doesn't say.</summary>
    public int RuntimeMajor => MajorOf(ProductVersion);

    /// <summary>The major version of a product version's text: the number before its first dot; 0 when there is none.</summary>
    /// <param name="version">The version's text.</param>
    /// <returns>The major version.</returns>
    internal static int MajorOf(string version)
    {
        ReadOnlySpan<char> text = version.AsSpan();
        int dot = text.IndexOf('.');
        return int.TryParse(dot < 0 ? text : text[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ? major : 0;
    }
}
