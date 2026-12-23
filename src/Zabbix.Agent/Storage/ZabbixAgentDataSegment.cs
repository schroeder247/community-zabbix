// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using Community.Zabbix.Hosting;

namespace Community.Zabbix.Storage;

/// <summary>A <see cref="ZabbixAgentDataItem"/>'s bytes in a <see cref="ZabbixAgentDataStore"/>'s files. Its id isn't among them: each session gives its own.</summary>
internal abstract class ZabbixAgentDataSegment : IZabbixSegmentRecord<ZabbixAgentDataItem>
{
    /// <inheritdoc/>
    public static ReadOnlySpan<byte> Signature => "ZBXAGNT\u0001"u8;

    /// <inheritdoc/>
    public static void Write(ArrayBufferWriter<byte> output, ZabbixAgentDataItem record)
    {
        ZabbixSegmentFormat.Write(output, unchecked((long)record.ItemId));
        ZabbixSegmentFormat.Write(output, record.Clock);
        ZabbixSegmentFormat.Write(output, record.Ns);
        ZabbixSegmentFormat.Write(output, record.State ?? 0);
        ZabbixSegmentFormat.Write(output, record.Value);
    }

    /// <inheritdoc/>
    public static ZabbixAgentDataItem Read(ref ReadOnlySpan<byte> bytes)
    {
        ulong itemId = unchecked((ulong)ZabbixSegmentFormat.ReadInt64(ref bytes));
        long clock = ZabbixSegmentFormat.ReadInt64(ref bytes);
        int ns = ZabbixSegmentFormat.ReadInt32(ref bytes);
        int state = ZabbixSegmentFormat.ReadInt32(ref bytes);
        return new ZabbixAgentDataItem(itemId, ZabbixSegmentFormat.ReadString(ref bytes), clock, ns, state == 0 ? null : state);
    }
}
