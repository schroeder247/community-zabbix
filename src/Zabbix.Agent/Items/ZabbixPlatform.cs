// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Community.Zabbix.Items;

/// <summary>
/// The system the process runs on, in the words a key's not-supported reason and a <see cref="PlatformNotSupportedException"/>
/// use (docs/design/decisions.md, "Platform-specific code is annotated, guarded and answered"): the operating system and
/// the process's architecture, "Linux (x64)", never a kernel build string.
/// </summary>
internal static class ZabbixPlatform
{
    /// <summary>Gets the system this process runs on: "Windows (x64)", "Linux (Arm64)", "macOS (Arm64)".</summary>
    public static string Running { get; } = Describe(SystemName(), RuntimeInformation.ProcessArchitecture);

    /// <summary>
    /// Gets whether the process runs on Linux or macOS, the two systems whose C library <see cref="ZabbixUnixCalls"/> calls:
    /// the guard a caller of those functions checks.
    /// </summary>
    [SupportedOSPlatformGuard("linux")]
    [SupportedOSPlatformGuard("macos")]
    public static bool IsUnix => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    /// <summary>A system and an architecture as the reasons name them: "Linux (x64)".</summary>
    /// <param name="system">The operating system's name.</param>
    /// <param name="architecture">The process's architecture.</param>
    /// <returns>The description.</returns>
    public static string Describe(string system, Architecture architecture) => $"{system} ({Name(architecture)})";

    /// <summary>
    /// What a direct call of a member that works only on <paramref name="answeredOn"/> throws elsewhere: "<paramref name="what"/>
    /// is Windows only; this process runs on Linux (x64)."
    /// </summary>
    /// <param name="what">What can't run here, as the sentence's subject: "A named-pipe diagnostics port".</param>
    /// <param name="answeredOn">The systems it runs on: "Windows", "Linux and macOS".</param>
    /// <returns>The exception to throw.</returns>
    public static PlatformNotSupportedException NotSupported(string what, string answeredOn) => new($"{what} is {answeredOn} only; this process runs on {Running}.");

    private static string SystemName() => OperatingSystem.IsWindows() ? "Windows"
        : OperatingSystem.IsLinux() ? "Linux"
        : OperatingSystem.IsMacOS() ? "macOS"
        : OperatingSystem.IsFreeBSD() ? "FreeBSD"
        : RuntimeInformation.OSDescription;

    private static string Name(Architecture architecture) => architecture switch
    {
        Architecture.X64 => "x64",
        Architecture.X86 => "x86",
        Architecture.Arm64 => "Arm64",
        Architecture.Arm => "Arm",
        _ => architecture.ToString(),
    };
}
