// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Community.Zabbix.Storage;

/// <summary>What a durable store's name becomes where it keeps its records: a table, a directory.</summary>
internal static class ZabbixStoreNames
{
    // The most a directory's name takes of the store's own.
    private const int MaxFolded = 80;

    /// <summary>The directory of the store <paramref name="store"/>'s own beneath <paramref name="directory"/>, as a full path.</summary>
    /// <param name="directory">The directory the stores share.</param>
    /// <param name="store">The store's name.</param>
    public static string LocationOf(string directory, string store) => Path.Combine(Path.GetFullPath(directory), Fold(store, MaxFolded));

    /// <summary>
    /// The name folded to lower-case letters, digits and <c>_</c>, at most <paramref name="longest"/> of them, then <c>_</c>
    /// and a short hash of the name as given, so two names that fold alike (<c>a-b</c>, <c>a_b</c>) stay apart.
    /// </summary>
    /// <param name="store">The store's name.</param>
    /// <param name="longest">The most characters of the name kept.</param>
    /// <returns>The folded name.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "PostgreSQL folds unquoted identifiers to lower case, and a file system may not tell cases apart.")]
    public static string Fold(string store, int longest)
    {
        var name = new StringBuilder(longest + 9);
        foreach (char c in store.AsSpan(0, Math.Min(store.Length, longest))) name.Append(char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_');
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(store));
        return name.Append(CultureInfo.InvariantCulture, $"_{Convert.ToHexStringLower(hash.AsSpan(0, 4))}").ToString();
    }
}
