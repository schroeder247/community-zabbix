// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;
using Community.Zabbix;

// Consumer-side prototypes. Keep them out of the shipping assemblies and public API snapshots.
internal static class BclCases
{
    private static bool ParseId<T>(ReadOnlySpan<byte> utf8, out T id) where T : struct, IZabbixId<T>
    {
        bool ok = ulong.TryParse(utf8, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value);
        ok = ok && utf8[^1] != 0;
        id = ok ? T.FromUInt64(value) : default;
        return ok;
    }

    private static void Compare(ZabbixPort p)
    {
        Span<char> chars = stackalloc char[64];
        Span<byte> utf8 = stackalloc byte[64];
        string expected = p.ToString();
        int n = expected.Length, k = Encoding.UTF8.GetByteCount(expected);
        if (!p.TryFormat(chars[..n], out int a) || a != n || !chars[..a].SequenceEqual(expected) ||
            !p.TryFormat(utf8[..k], out int b) || b != k || Encoding.UTF8.GetString(utf8[..b]) != expected ||
            p.TryFormat(chars[..(n - 1)], out a) || a != 0 ||
            p.TryFormat(utf8[..(k - 1)], out b) || b != 0)
            throw new InvalidOperationException($"Format changed for {expected}");
    }

    public static void Run()
    {
        string[] cases = ["", "0", "00001", "-1", "+1", " 42", "42 ", "42", "1.5", "1,000",
                          "18446744073709551615", "18446744073709551616", "４２", "42\0"];
        foreach (string s in cases)
        {
            bool parsed = ZabbixHostId.TryParse(s.AsSpan(), null, out var current);
            if (parsed != ParseId<ZabbixHostId>(Encoding.UTF8.GetBytes(s), out var candidate) || current != candidate)
                throw new InvalidOperationException($"Byte parser diverges on {System.Text.Json.JsonSerializer.Serialize(s)}");
        }
        if (ParseId<ZabbixHostId>([0xff], out _)) throw new InvalidOperationException("Invalid UTF-8 accepted");
        Console.WriteLine($"ID parity on {cases.Length} strings, trailing NUL accepted: {ZabbixHostId.TryParse("42\0", null, out _)}");

        for (int i = 0; i <= 65535; i++) Compare(ZabbixPort.FromInt32(i));
        Compare(ZabbixPort.Parse("{$AGENT_PORT}"));
        Span<char> buffer = stackalloc char[5];
        Span<byte> utf8 = stackalloc byte[5];
        var port = ZabbixPort.FromInt32(10051);
        for (int i = 0; i < 1000; i++)
        {
            port.TryFormat(buffer, out _);
            port.TryFormat(utf8, out _);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++)
            if (!port.TryFormat(buffer, out int chars) || chars != 5 ||
                !port.TryFormat(utf8, out int count) || count != 5) throw new FormatException();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (bytes != 0) throw new InvalidOperationException($"Numeric port formatting allocated {bytes} bytes");
        Console.WriteLine($"All numeric ports and one macro passed. Allocated bytes for 10k char and UTF-8 pairs: {bytes}");
    }
}
