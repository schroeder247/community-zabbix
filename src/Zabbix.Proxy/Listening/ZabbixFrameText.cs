// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Text;
using System.Text.Unicode;

namespace Community.Zabbix.Listening;

/// <summary>The text a sender or an agent put in a frame, which isn't always UTF-8.</summary>
internal static class ZabbixFrameText
{
    /// <summary>
    /// The payload with each invalid byte sequence replaced by <c>?</c>, as upstream takes a value
    /// (<c>zbx_replace_invalid_utf8</c>); the payload itself when it's valid. <c>zabbix_sender</c> and the agents send a
    /// value's bytes as they are, a Latin-1 line of a log among them. A JSON reader refuses the whole frame over one such
    /// byte, which would lose every other value in it, and an agent would send the same frame again for ever.
    /// </summary>
    public static ReadOnlyMemory<byte> Repair(ReadOnlyMemory<byte> payload)
    {
        if (Utf8.IsValid(payload.Span)) return payload;
        var repaired = new ArrayBufferWriter<byte>(payload.Length);
        ReadOnlySpan<byte> rest = payload.Span;
        while (!rest.IsEmpty)
        {
            int valid = rest.Length;
            int invalid = 0;
            for (int at = 0; at < rest.Length;)
            {
                if (rest[at] < 0x80)
                {
                    at++;
                    continue;
                }
                OperationStatus status = Rune.DecodeFromUtf8(rest[at..], out _, out int consumed);
                if (status != OperationStatus.Done)
                {
                    valid = at;
                    invalid = consumed;
                    break;
                }
                at += consumed;
            }
            repaired.Write(rest[..valid]);
            if (invalid > 0) repaired.Write("?"u8);
            rest = rest[(valid + invalid)..];
        }
        return repaired.WrittenMemory;
    }
}
