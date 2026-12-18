// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;

namespace Community.Zabbix.DotNet;

/// <summary>
/// The running process behind a diagnostics port. A scan finds a port before it reads the process's start, and the process
/// may exit between the two, which is the usual case for a short-lived tool, not an error.
/// </summary>
internal static class ZabbixDotNetProcesses
{
    /// <summary>The process with <paramref name="processId"/>, or <see langword="null"/> when none runs.</summary>
    /// <param name="processId">The process id.</param>
    /// <returns>The process, which the caller disposes.</returns>
    public static Process? Find(int processId)
    {
#if NET11_0_OR_GREATER
        // .NET 11's lookup answers a process that has gone without throwing (docs/adr/0029-target-frameworks.md).
        return Process.TryGetProcessById(processId, out Process? process) ? process : null;
#else
        try
        {
            return Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return null;                                                                 // no such process
        }
#endif
    }
}
