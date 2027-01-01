// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;

namespace Community.Zabbix.Storage;

/// <summary>A <see cref="ZabbixValue"/>'s bytes in a <see cref="ZabbixFileStore"/>'s files.</summary>
internal abstract class ZabbixValueSegment : IZabbixSegmentRecord<ZabbixValue>
{
    private const byte Supported = 1;
    private const byte HasLog = 2;

    private const byte HasTimestamp = 1;
    private const byte HasSource = 2;
    private const byte HasSeverity = 4;
    private const byte HasEventId = 8;
    private const byte HasLastLogSize = 16;
    private const byte HasModifiedTime = 32;

    /// <inheritdoc/>
    public static ReadOnlySpan<byte> Signature => "ZBXSTOR\u0001"u8;

    /// <inheritdoc/>
    public static void Write(ArrayBufferWriter<byte> output, ZabbixValue record)
    {
        output.GetSpan(1)[0] = (byte)((record.IsSupported ? Supported : 0) | (record.Log is null ? 0 : HasLog));
        output.Advance(1);
        ZabbixSegmentFormat.Write(output, record.Instant.Seconds);
        ZabbixSegmentFormat.Write(output, record.Instant.Nanoseconds);
        ZabbixSegmentFormat.Write(output, record.HostName);
        ZabbixSegmentFormat.Write(output, record.Key.ToString());
        ZabbixSegmentFormat.Write(output, record.Value);
        if (record.Log is { } log) WriteLog(output, log);
    }

    /// <inheritdoc/>
    public static ZabbixValue Read(ref ReadOnlySpan<byte> bytes)
    {
        byte flags = ZabbixSegmentFormat.ReadByte(ref bytes);
        long seconds = ZabbixSegmentFormat.ReadInt64(ref bytes);
        var clock = new ZabbixClock(seconds, ZabbixSegmentFormat.ReadInt32(ref bytes));
        string host = ZabbixSegmentFormat.ReadString(ref bytes);
        string key = ZabbixSegmentFormat.ReadString(ref bytes);
        string text = ZabbixSegmentFormat.ReadString(ref bytes);
        return new ZabbixValue(host, key, text, clock) { IsSupported = (flags & Supported) != 0, Log = (flags & HasLog) != 0 ? ReadLog(ref bytes) : null };
    }

    private static void WriteLog(ArrayBufferWriter<byte> output, ZabbixLogDetails log)
    {
        output.GetSpan(1)[0] = (byte)((log.Timestamp is null ? 0 : HasTimestamp) | (log.Source is null ? 0 : HasSource) | (log.Severity is null ? 0 : HasSeverity)
            | (log.EventId is null ? 0 : HasEventId) | (log.LastLogSize is null ? 0 : HasLastLogSize) | (log.ModifiedTime is null ? 0 : HasModifiedTime));
        output.Advance(1);
        if (log.Timestamp is { } timestamp) ZabbixSegmentFormat.Write(output, timestamp.UtcTicks);
        if (log.Source is { } source) ZabbixSegmentFormat.Write(output, source);
        if (log.Severity is { } severity) ZabbixSegmentFormat.Write(output, severity);
        if (log.EventId is { } eventId) ZabbixSegmentFormat.Write(output, eventId);
        if (log.LastLogSize is { } lastLogSize) ZabbixSegmentFormat.Write(output, lastLogSize);
        if (log.ModifiedTime is { } modified) ZabbixSegmentFormat.Write(output, modified.UtcTicks);
    }

    private static ZabbixLogDetails ReadLog(ref ReadOnlySpan<byte> bytes)
    {
        byte has = ZabbixSegmentFormat.ReadByte(ref bytes);
        return new ZabbixLogDetails
        {
            Timestamp = (has & HasTimestamp) != 0 ? new DateTimeOffset(ZabbixSegmentFormat.ReadInt64(ref bytes), TimeSpan.Zero) : null,
            Source = (has & HasSource) != 0 ? ZabbixSegmentFormat.ReadString(ref bytes) : null,
            Severity = (has & HasSeverity) != 0 ? ZabbixSegmentFormat.ReadInt32(ref bytes) : null,
            EventId = (has & HasEventId) != 0 ? ZabbixSegmentFormat.ReadInt64(ref bytes) : null,
            LastLogSize = (has & HasLastLogSize) != 0 ? ZabbixSegmentFormat.ReadInt64(ref bytes) : null,
            ModifiedTime = (has & HasModifiedTime) != 0 ? new DateTimeOffset(ZabbixSegmentFormat.ReadInt64(ref bytes), TimeSpan.Zero) : null,
        };
    }
}
