// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Community.Zabbix.Analyzers;

/// <summary>
/// A call to an API that only some systems have compiles only when it is guarded or its caller carries the same platform
/// (CA1416, an error; docs/design/decisions.md, "Platform-specific code is annotated, guarded and answered"): the
/// Windows-only API, the API every system but Windows has, and the framework's own Windows-only registry, each unguarded,
/// fail the build; each guarded, through <see cref="OperatingSystem"/> or a custom guard, passes.
/// </summary>
public static class PlatformsProbe
{
    /// <summary>Gets whether the process runs on Windows, as a custom guard.</summary>
    [SupportedOSPlatformGuard("windows")]
    public static bool OnWindows => OperatingSystem.IsWindows();

    /// <summary>Calls each platform's API, guarded and not.</summary>
    /// <returns>Nothing useful.</returns>
    public static int Call()
    {
        int calls = WindowsOnly();                                                         // expect: CA1416
        calls += AllButWindows();                                                          // expect: CA1416
        calls += Registry.LocalMachine.SubKeyCount;                                        // expect: CA1416
        if (OperatingSystem.IsWindows()) calls += WindowsOnly() + Registry.LocalMachine.SubKeyCount;
        if (OnWindows) calls += WindowsOnly();
        if (!OperatingSystem.IsWindows()) calls += AllButWindows();
        return calls;
    }

    [SupportedOSPlatform("windows")]
    private static int WindowsOnly() => 1;

    [UnsupportedOSPlatform("windows")]
    private static int AllButWindows() => 1;
}
