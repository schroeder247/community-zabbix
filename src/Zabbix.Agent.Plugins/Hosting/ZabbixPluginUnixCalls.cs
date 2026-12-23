// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

// A library the platform calls name comes from the system, never from beside the application, nor from a plugin's folder.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Community.Zabbix.Hosting;

/// <summary>
/// The C library functions the plugin loader calls on Linux and macOS to say who owns a plugin's files, which .NET doesn't
/// expose: the process's effective user and a file's owner. The structures are read by offset from the C headers, as the
/// agent's file keys read them (docs/adr/0009-bundled-items.md §6): <c>statx</c>'s <c>stx_uid</c> on Linux, <c>stat</c>'s
/// <c>st_uid</c> with 64-bit inodes on macOS.
/// </summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macos")]
internal static partial class ZabbixPluginUnixCalls
{
    private const string LibC = "libc";
    private const int CurrentDirectory = -100;      // AT_FDCWD
    private const uint OwnerOnly = 0x8;             // STATX_UID
    private const int StatBytes = 256;
    private const int LinuxOwnerOffset = 20;        // struct statx: stx_mask, stx_blksize, stx_attributes, then stx_nlink, stx_uid
    private const int MacOwnerOffset = 16;          // struct stat: st_dev, st_mode, st_nlink, st_ino, then st_uid

    /// <summary>The process's effective user id: the account a plugin runs with.</summary>
    public static uint EffectiveUserId() => GetEffectiveUserId();

    /// <summary>The user id that owns <paramref name="path"/>, following a link to what it names, as the file mode is read.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The owner's id.</returns>
    /// <exception cref="IOException">The file's owner can't be read.</exception>
    public static uint OwnerOf(string path)
    {
        Span<byte> buffer = stackalloc byte[StatBytes];
        buffer.Clear();
        int result;
        try
        {
            result = OperatingSystem.IsLinux() ? Statx(CurrentDirectory, path, 0, OwnerOnly, ref buffer[0])
                : RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? MacStat(path, ref buffer[0])
                : MacStatX64(path, ref buffer[0]);
        }
        catch (EntryPointNotFoundException missing)
        {
            // statx: glibc 2.28, musl 1.2.5.
            throw new IOException($"The owner of {path} can't be read: this system's C library has no statx.", missing);
        }
        if (result != 0)
            throw new IOException($"The owner of {path} can't be read: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
        return MemoryMarshal.Read<uint>(buffer[(OperatingSystem.IsLinux() ? LinuxOwnerOffset : MacOwnerOffset)..]);
    }

    [LibraryImport(LibC, EntryPoint = "geteuid")]
    private static partial uint GetEffectiveUserId();

    [LibraryImport(LibC, EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int Statx(int directory, string path, int flags, uint mask, ref byte buffer);

    [LibraryImport(LibC, EntryPoint = "stat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int MacStat(string path, ref byte buffer);

    [LibraryImport(LibC, EntryPoint = "stat$INODE64", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int MacStatX64(string path, ref byte buffer);
}
