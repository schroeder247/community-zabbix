// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Community.Zabbix.Storage;

/// <summary>
/// The bytes of a <see cref="ZabbixFileStore"/>'s segment files. A file is its eight-byte signature and then frames; a frame
/// is the length of its body, the CRC-32C of the body, and the body. A commit is one frame, so it's whole or it isn't there.
/// All integers are little-endian.
/// </summary>
/// <remarks>
/// An append's body is <c>1</c>, the first record's sequence, how many records follow, and each record behind its length; the
/// sequences run on from the first. A removal's body is <c>2</c>, the first sequence removed, and the last.
/// </remarks>
internal static class ZabbixSegmentFormat
{
    public const int FrameHeader = 8;
    private const byte AppendKind = 1;
    private const byte RemoveKind = 2;
    private const int AppendHeader = 13;
    private const int RemoveLength = 17;

    private const byte Supported = 1;
    private const byte HasLog = 2;

    private const byte HasTimestamp = 1;
    private const byte HasSource = 2;
    private const byte HasSeverity = 4;
    private const byte HasEventId = 8;
    private const byte HasLastLogSize = 16;
    private const byte HasModifiedTime = 32;

    /// <summary>What a segment file starts with; its last byte is the format's version.</summary>
    public static ReadOnlySpan<byte> Signature => "ZBXSTOR\u0001"u8;

    /// <summary>Writes the frame of one commit.</summary>
    public static void WriteAppend(ArrayBufferWriter<byte> output, long first, IReadOnlyList<ZabbixStoreEntry<ZabbixValue>> records)
    {
        int start = output.WrittenCount;
        output.Advance(Clear(output.GetSpan(FrameHeader), FrameHeader));
        output.GetSpan(1)[0] = AppendKind;
        output.Advance(1);
        Write(output, first);
        Write(output, records.Count);
        foreach (ZabbixStoreEntry<ZabbixValue> record in records) WriteRecord(output, record);
        Seal(output, start);
    }

    /// <summary>Writes the frame of one removal.</summary>
    public static void WriteRemove(ArrayBufferWriter<byte> output, long first, long last)
    {
        int start = output.WrittenCount;
        output.Advance(Clear(output.GetSpan(FrameHeader), FrameHeader));
        output.GetSpan(1)[0] = RemoveKind;
        output.Advance(1);
        Write(output, first);
        Write(output, last);
        Seal(output, start);
    }

    /// <summary>How long the frame at the start of <paramref name="bytes"/> says it is, header included; 0 when no frame says so.</summary>
    public static long FrameLength(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < FrameHeader) return 0;
        int body = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        return body < AppendHeader ? 0 : (long)body + FrameHeader;                      // a hole of zeros is not a frame
    }

    /// <summary>Whether the frame's body is the one its checksum was taken of, and one this format has.</summary>
    public static bool IsWhole(ReadOnlySpan<byte> frame)
    {
        ReadOnlySpan<byte> body = frame[FrameHeader..];
        return BinaryPrimitives.ReadUInt32LittleEndian(frame[4..]) == Checksum(body) && (body[0] == AppendKind || (body[0] == RemoveKind && body.Length == RemoveLength));
    }

    /// <summary>Reads a whole frame's removal, if it is one.</summary>
    public static bool TryReadRemove(ReadOnlySpan<byte> frame, out long first, out long last)
    {
        ReadOnlySpan<byte> body = frame[FrameHeader..];
        bool removal = body[0] == RemoveKind;
        first = removal ? BinaryPrimitives.ReadInt64LittleEndian(body[1..]) : 0;
        last = removal ? BinaryPrimitives.ReadInt64LittleEndian(body[9..]) : 0;
        return removal;
    }

    /// <summary>Reads which sequences a whole frame of records holds.</summary>
    public static (long First, int Count) ReadAppend(ReadOnlySpan<byte> frame)
        => (BinaryPrimitives.ReadInt64LittleEndian(frame[(FrameHeader + 1)..]), BinaryPrimitives.ReadInt32LittleEndian(frame[(FrameHeader + 9)..]));

    /// <summary>Reads the records of a whole frame that <paramref name="wanted"/> answers true for, until <paramref name="output"/> holds <paramref name="most"/>.</summary>
    public static void ReadRecords(ReadOnlySpan<byte> frame, Func<long, bool> wanted, List<ZabbixStoreEntry<ZabbixValue>> output, int most)
    {
        (long sequence, int count) = ReadAppend(frame);
        ReadOnlySpan<byte> rest = frame[(FrameHeader + AppendHeader)..];
        for (int i = 0; i < count && output.Count < most; i++, sequence++)
        {
            int length = ReadInt32(ref rest);
            if (wanted(sequence)) output.Add(ReadRecord(sequence, rest[..length]));
            rest = rest[length..];
        }
    }

    private static void WriteRecord(ArrayBufferWriter<byte> output, in ZabbixStoreEntry<ZabbixValue> entry)
    {
        int start = output.WrittenCount;
        output.Advance(Clear(output.GetSpan(4), 4));
        ZabbixValue value = entry.Record;
        Write(output, entry.Timestamp.UtcTicks);
        output.GetSpan(1)[0] = (byte)((value.IsSupported ? Supported : 0) | (value.Log is null ? 0 : HasLog));
        output.Advance(1);
        Write(output, value.Instant.Seconds);
        Write(output, value.Instant.Nanoseconds);
        Write(output, value.HostName);
        Write(output, value.Key.ToString());
        Write(output, value.Value);
        if (value.Log is { } log) WriteLog(output, log);
        BinaryPrimitives.WriteInt32LittleEndian(Written(output, start), output.WrittenCount - start - 4);
    }

    private static ZabbixStoreEntry<ZabbixValue> ReadRecord(long sequence, ReadOnlySpan<byte> bytes)
    {
        long stored = ReadInt64(ref bytes);
        byte flags = ReadByte(ref bytes);
        long seconds = ReadInt64(ref bytes);
        var clock = new ZabbixClock(seconds, ReadInt32(ref bytes));
        string host = ReadString(ref bytes);
        string key = ReadString(ref bytes);
        string text = ReadString(ref bytes);
        var value = new ZabbixValue(host, key, text, clock) { IsSupported = (flags & Supported) != 0, Log = (flags & HasLog) != 0 ? ReadLog(ref bytes) : null };
        return new ZabbixStoreEntry<ZabbixValue>(sequence, new DateTimeOffset(stored, TimeSpan.Zero), value);
    }

    private static void WriteLog(ArrayBufferWriter<byte> output, ZabbixLogDetails log)
    {
        output.GetSpan(1)[0] = (byte)((log.Timestamp is null ? 0 : HasTimestamp) | (log.Source is null ? 0 : HasSource) | (log.Severity is null ? 0 : HasSeverity)
            | (log.EventId is null ? 0 : HasEventId) | (log.LastLogSize is null ? 0 : HasLastLogSize) | (log.ModifiedTime is null ? 0 : HasModifiedTime));
        output.Advance(1);
        if (log.Timestamp is { } timestamp) Write(output, timestamp.UtcTicks);
        if (log.Source is { } source) Write(output, source);
        if (log.Severity is { } severity) Write(output, severity);
        if (log.EventId is { } eventId) Write(output, eventId);
        if (log.LastLogSize is { } lastLogSize) Write(output, lastLogSize);
        if (log.ModifiedTime is { } modified) Write(output, modified.UtcTicks);
    }

    private static ZabbixLogDetails ReadLog(ref ReadOnlySpan<byte> bytes)
    {
        byte has = ReadByte(ref bytes);
        return new ZabbixLogDetails
        {
            Timestamp = (has & HasTimestamp) != 0 ? new DateTimeOffset(ReadInt64(ref bytes), TimeSpan.Zero) : null,
            Source = (has & HasSource) != 0 ? ReadString(ref bytes) : null,
            Severity = (has & HasSeverity) != 0 ? ReadInt32(ref bytes) : null,
            EventId = (has & HasEventId) != 0 ? ReadInt64(ref bytes) : null,
            LastLogSize = (has & HasLastLogSize) != 0 ? ReadInt64(ref bytes) : null,
            ModifiedTime = (has & HasModifiedTime) != 0 ? new DateTimeOffset(ReadInt64(ref bytes), TimeSpan.Zero) : null,
        };
    }

    // The frame's length and checksum, known once its body is written.
    private static void Seal(ArrayBufferWriter<byte> output, int start)
    {
        Span<byte> frame = Written(output, start);
        BinaryPrimitives.WriteInt32LittleEndian(frame, frame.Length - FrameHeader);
        BinaryPrimitives.WriteUInt32LittleEndian(frame[4..], Checksum(frame[FrameHeader..]));
    }

    // What was written from start on, to fill in: the writer hands out only what comes next, so its own memory is reached
    // through the one view it gives of what is written.
    private static Span<byte> Written(ArrayBufferWriter<byte> output, int start)
        => System.Runtime.InteropServices.MemoryMarshal.AsMemory(output.WrittenMemory).Span[start..];

    // CRC-32C over eight bytes at a time, which the processor computes itself where it can.
    private static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        while (bytes.Length >= sizeof(ulong))
        {
            crc = BitOperations.Crc32C(crc, BinaryPrimitives.ReadUInt64LittleEndian(bytes));
            bytes = bytes[sizeof(ulong)..];
        }
        foreach (byte b in bytes) crc = BitOperations.Crc32C(crc, b);
        return ~crc;
    }

    private static int Clear(Span<byte> span, int count)
    {
        span[..count].Clear();
        return count;
    }

    private static void Write(ArrayBufferWriter<byte> output, long value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(output.GetSpan(sizeof(long)), value);
        output.Advance(sizeof(long));
    }

    private static void Write(ArrayBufferWriter<byte> output, int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(output.GetSpan(sizeof(int)), value);
        output.Advance(sizeof(int));
    }

    private static void Write(ArrayBufferWriter<byte> output, string value)
    {
        int length = Encoding.UTF8.GetByteCount(value);
        Write(output, length);
        output.Advance(Encoding.UTF8.GetBytes(value, output.GetSpan(length)));
    }

    private static byte ReadByte(ref ReadOnlySpan<byte> bytes)
    {
        byte value = bytes[0];
        bytes = bytes[1..];
        return value;
    }

    private static int ReadInt32(ref ReadOnlySpan<byte> bytes)
    {
        int value = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        bytes = bytes[sizeof(int)..];
        return value;
    }

    private static long ReadInt64(ref ReadOnlySpan<byte> bytes)
    {
        long value = BinaryPrimitives.ReadInt64LittleEndian(bytes);
        bytes = bytes[sizeof(long)..];
        return value;
    }

    private static string ReadString(ref ReadOnlySpan<byte> bytes)
    {
        int length = ReadInt32(ref bytes);
        string value = Encoding.UTF8.GetString(bytes[..length]);
        bytes = bytes[length..];
        return value;
    }
}
