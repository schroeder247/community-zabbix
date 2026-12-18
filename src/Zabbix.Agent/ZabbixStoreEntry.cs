// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>
/// A record as a store holds it: the <see cref="Sequence"/> the store gave it when it was admitted, when it was
/// <see cref="Timestamp"/>, and the record. Sequences only grow: within one store's life, and — for a durable store —
/// across restarts, because the sequence is written with the record. It is therefore an id a protocol can carry and a
/// peer can de-duplicate on (Zabbix's <c>proxy data</c> <c>id</c>, checked against the session's <c>last_id</c>). The default
/// value is a value of zeros: sequence 0, stored at <see cref="DateTimeOffset.MinValue"/>, and <c>default(T)</c> as the
/// record, which is <see langword="null"/> for a reference <typeparamref name="T"/>.
/// </summary>
/// <typeparam name="T">The record.</typeparam>
public readonly record struct ZabbixStoreEntry<T>
{
    /// <summary>Initializes an entry.</summary>
    /// <param name="sequence">The store's id for the record, positive and increasing in admission order.</param>
    /// <param name="timestamp">When the record entered the store (Zabbix's <c>write_clock</c>): the age an offline buffer trims by.</param>
    /// <param name="record">The record.</param>
    public ZabbixStoreEntry(long sequence, DateTimeOffset timestamp, T record)
    {
        Sequence = sequence;
        Timestamp = timestamp;
        Record = record;
    }

    /// <summary>Gets the store's id for the record, positive and increasing in admission order.</summary>
    public long Sequence { get; init; }

    /// <summary>Gets when the record entered the store (Zabbix's <c>write_clock</c>): the age an offline buffer trims by.</summary>
    public DateTimeOffset Timestamp { get; init; }

    /// <summary>Gets the record.</summary>
    public T Record { get; init; }

    /// <summary>Gets the entry's parts, as a tuple takes them: <c>var (sequence, timestamp, record) = entry</c>.</summary>
    /// <param name="sequence">The store's id for the record.</param>
    /// <param name="timestamp">When the record entered the store.</param>
    /// <param name="record">The record.</param>
    public void Deconstruct(out long sequence, out DateTimeOffset timestamp, out T record)
    {
        sequence = Sequence;
        timestamp = Timestamp;
        record = Record;
    }
}
