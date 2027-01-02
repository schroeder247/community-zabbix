// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;

namespace WindowsHostDiscovery;

/// <summary>A computer account, as far as Zabbix needs to know it.</summary>
/// <param name="Id">Its objectGUID, which stays the same when it's renamed or moved.</param>
/// <param name="Name">Its name, which is also what a Zabbix agent on Windows calls itself.</param>
/// <param name="DistinguishedName">Where it is in the directory.</param>
/// <param name="DnsName">Its DNS name, or <see langword="null"/> until it has joined the
/// domain.</param>
/// <param name="OperatingSystem">Its operating system, as it reported it.</param>
/// <param name="IsEnabled">Whether the account is enabled.</param>
internal sealed record Computer(
    Guid Id,
    string Name,
    string DistinguishedName,
    string? DnsName = null,
    string? OperatingSystem = null,
    bool IsEnabled = true)
{
    /// <summary>
    /// The containers it's in, outermost first:
    /// <c>CN=WEB-01,OU=Web,OU=Servers,DC=corp,DC=example</c> is in <c>Servers/Web</c>, which is how
    /// Zabbix writes nested groups.
    /// </summary>
    public string Path
    {
        get
        {
            IEnumerable<string> units = Split(DistinguishedName)
                .Skip(1)
                .Where(part => !part.StartsWith("DC=", StringComparison.OrdinalIgnoreCase))
                .Select(part => part[(part.IndexOf('=', StringComparison.Ordinal) + 1)..])
                .Select(name => Unescape(name).Replace('/', '_'))
                .Reverse();
            return string.Join('/', units);
        }
    }

    /// <summary>Whether it's in the unit, or in one below it.</summary>
    public bool IsIn(string organizationalUnit)
        => DistinguishedName.EndsWith("," + organizationalUnit, StringComparison.OrdinalIgnoreCase);

    // At the commas a backslash doesn't escape.
    private static List<string> Split(string distinguishedName)
    {
        List<string> parts = [];
        int start = 0;
        for (int i = 0; i < distinguishedName.Length; i++)
        {
            if (distinguishedName[i] == '\\')
            {
                i++;
            }
            else if (distinguishedName[i] == ',')
            {
                parts.Add(distinguishedName[start..i]);
                start = i + 1;
            }
        }

        parts.Add(distinguishedName[start..]);
        return parts;
    }

    // RFC 4514: a backslash escapes the character after it, or gives one byte of UTF-8 in two hex
    // digits.
    private static string Unescape(string value)
    {
        if (!value.Contains('\\', StringComparison.Ordinal))
            return value;
        List<byte> bytes = [];
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\'
                && byte.TryParse(
                    value.AsSpan(i + 1, Math.Min(2, value.Length - i - 1)),
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out byte hex)
                && i + 2 < value.Length)
            {
                bytes.Add(hex);
                i += 2;
                continue;
            }

            if (value[i] == '\\' && i + 1 < value.Length)
                i++;
            int length = char.IsHighSurrogate(value[i]) && i + 1 < value.Length ? 2 : 1;
            bytes.AddRange(Encoding.UTF8.GetBytes(value.Substring(i, length)));
            i += length - 1;
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }
}
