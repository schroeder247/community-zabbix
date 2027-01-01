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
/// The bytes of a durable store's segment files (<see cref="ZabbixSegmentLog{T, TFormat}"/>). A file is its record's eight-byte signature and then frames; a frame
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

    /// <summary>Writes the frame of one commit.</summary>
    public static void WriteAppend<T, TFormat>(ArrayBufferWriter<byte> output, long first, IReadOnlyList<ZabbixStoreEntry<T>> records)
        where TFormat : IZabbixSegmentRecord<T>
    {
        int start = output.WrittenCount;
        output.Advance(Clear(output.GetSpan(FrameHeader), FrameHeader));
        output.GetSpan(1)[0] = AppendKind;
        output.Advance(1);
        Write(output, first);
        Write(output, records.Count);
        foreach (ZabbixStoreEntry<T> record in records) WriteRecord<T, TFormat>(output, record);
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
    public static void ReadRecords<T, TFormat>(ReadOnlySpan<byte> frame, Func<long, bool> wanted, List<ZabbixStoreEntry<T>> output, int most)
        where TFormat : IZabbixSegmentRecord<T>
    {
        (long sequence, int count) = ReadAppend(frame);
        ReadOnlySpan<byte> rest = frame[(FrameHeader + AppendHeader)..];
        for (int i = 0; i < count && output.Count < most; i++, sequence++)
        {
            int length = ReadInt32(ref rest);
            if (wanted(sequence)) output.Add(ReadRecord<T, TFormat>(sequence, rest[..length]));
            rest = rest[length..];
        }
    }

    private static void WriteRecord<T, TFormat>(ArrayBufferWriter<byte> output, in ZabbixStoreEntry<T> entry)
        where TFormat : IZabbixSegmentRecord<T>
    {
        int start = output.WrittenCount;
        output.Advance(Clear(output.GetSpan(4), 4));
        Write(output, entry.Timestamp.UtcTicks);
        TFormat.Write(output, entry.Record);
        BinaryPrimitives.WriteInt32LittleEndian(Written(output, start), output.WrittenCount - start - 4);
    }

    private static ZabbixStoreEntry<T> ReadRecord<T, TFormat>(long sequence, ReadOnlySpan<byte> bytes)
        where TFormat : IZabbixSegmentRecord<T>
    {
        long stored = ReadInt64(ref bytes);
        return new ZabbixStoreEntry<T>(sequence, new DateTimeOffset(stored, TimeSpan.Zero), TFormat.Read(ref bytes));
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

    public static void Write(ArrayBufferWriter<byte> output, long value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(output.GetSpan(sizeof(long)), value);
        output.Advance(sizeof(long));
    }

    public static void Write(ArrayBufferWriter<byte> output, int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(output.GetSpan(sizeof(int)), value);
        output.Advance(sizeof(int));
    }

    public static void Write(ArrayBufferWriter<byte> output, string value)
    {
        int length = Encoding.UTF8.GetByteCount(value);
        Write(output, length);
        output.Advance(Encoding.UTF8.GetBytes(value, output.GetSpan(length)));
    }

    public static byte ReadByte(ref ReadOnlySpan<byte> bytes)
    {
        byte value = bytes[0];
        bytes = bytes[1..];
        return value;
    }

    public static int ReadInt32(ref ReadOnlySpan<byte> bytes)
    {
        int value = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        bytes = bytes[sizeof(int)..];
        return value;
    }

    public static long ReadInt64(ref ReadOnlySpan<byte> bytes)
    {
        long value = BinaryPrimitives.ReadInt64LittleEndian(bytes);
        bytes = bytes[sizeof(long)..];
        return value;
    }

    public static string ReadString(ref ReadOnlySpan<byte> bytes)
    {
        int length = ReadInt32(ref bytes);
        string value = Encoding.UTF8.GetString(bytes[..length]);
        bytes = bytes[length..];
        return value;
    }
}
