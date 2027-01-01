// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;

namespace Community.Zabbix.Storage;

/// <summary>The bytes a record takes in a segment file: what a <see cref="ZabbixSegmentLog{T, TFormat}"/> of <typeparamref name="T"/> writes and reads.</summary>
/// <typeparam name="T">The record.</typeparam>
internal interface IZabbixSegmentRecord<T>
{
    /// <summary>What a segment file of such records starts with: seven bytes that name the record, and the format's version.</summary>
    static abstract ReadOnlySpan<byte> Signature { get; }

    /// <summary>Writes one record.</summary>
    static abstract void Write(ArrayBufferWriter<byte> output, T record);

    /// <summary>Reads what <see cref="Write"/> wrote.</summary>
    static abstract T Read(ref ReadOnlySpan<byte> bytes);
}
