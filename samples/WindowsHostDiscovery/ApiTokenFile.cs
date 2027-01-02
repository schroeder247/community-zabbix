// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace WindowsHostDiscovery;

/// <summary>
/// The API token, encrypted with Windows' data protection (DPAPI) under the machine's key: a copy
/// of the file, in a backup for example, can't be read on another machine. On this one any account
/// could decrypt it, so Install-Service.ps1 lets only administrators and the service open the
/// folder.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ApiTokenFile
{
    private static readonly string s_file = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "WindowsHostDiscovery",
        "token.bin");

    /// <summary>Reads the token, or returns <see langword="null"/> when none was kept.</summary>
    public static string? Read() => File.Exists(s_file)
        ? Encoding.UTF8.GetString(
            ProtectedData.Unprotect(
                File.ReadAllBytes(s_file),
                null,
                DataProtectionScope.LocalMachine))
        : null;

    /// <summary>Keeps a token.</summary>
    /// <returns>The program's exit code.</returns>
    public static int Write(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            Console.Error.WriteLine("Give the token on the standard input, on one line.");
            return 2;
        }

        // The folder is the installer's, with its permissions. One made here would let every user
        // read the file.
        if (!Directory.Exists(Path.GetDirectoryName(s_file)))
        {
            Console.Error.WriteLine(
                $"{Path.GetDirectoryName(s_file)} doesn't exist. Run Install-Service.ps1 first.");
            return 1;
        }

        File.WriteAllBytes(
            s_file,
            ProtectedData.Protect(
                Encoding.UTF8.GetBytes(token.Trim()),
                null,
                DataProtectionScope.LocalMachine));
        Console.WriteLine($"Kept in {s_file}.");
        return 0;
    }
}
