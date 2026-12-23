// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Threading.Channels;

namespace Community.Zabbix;

/// <summary>
/// Represents a store's policy: its name, and the rules it keeps records by. What the store does at its threshold is the
/// platform's own vocabulary, <see cref="BoundedChannelFullMode"/>; which records are admitted or discarded is a selection
/// only the caller can state, so those two are predicates. Immutable: a store keeps the policy it was built with, and a
/// variant is <c>policy with { … }</c>.
/// </summary>
/// <typeparam name="T">The record.</typeparam>
public sealed record ZabbixStorePolicy<T>
{
    /// <summary>
    /// The store's name: the tag on its telemetry, and a durable store's table or file. <c>default</c> unless set. A
    /// component names the stores it builds after itself, and each destination's after its nodes too.
    /// </summary>
    public string Name { get; init; } = "default";

    /// <summary>
    /// The item cap: <see cref="DefaultMaxItems"/> unless set, <see langword="null"/> for no cap. The store's bound is its own
    /// count, never the machine's memory load: a busy neighbour must not make an agent drop its samples (the runtime's
    /// high-memory-load figure is system-wide, and a store gated on it would lose everything on a loaded host).
    /// </summary>
    public int? MaxItems { get; init; } = DefaultMaxItems;

    /// <summary>
    /// The cap a store carries unless told otherwise. One sample a second for a day is 86,400 records; 100,000 is that
    /// rounded up, about 28 hours, so an agent or proxy cut off from its server overnight loses nothing at the default
    /// cadence. A value of a few hundred bytes (host, key, value, clock) makes it some tens of megabytes held in memory,
    /// less than the runtime's own working set; upstream's proxy defaults its memory buffer to none and its database to
    /// unbounded, so a cap is the SDK's own choice and <see langword="null"/> restores upstream's.
    /// </summary>
    public const int DefaultMaxItems = 100_000;

    /// <summary>
    /// What happens at the threshold, in the channel's own words: <see cref="BoundedChannelFullMode.DropOldest"/> sheds the
    /// oldest held record (the monitoring default), <see cref="BoundedChannelFullMode.DropWrite"/> refuses the incoming one,
    /// <see cref="BoundedChannelFullMode.DropNewest"/> evicts the newest held one, and <see cref="BoundedChannelFullMode.Wait"/>
    /// drops nothing and paces the writer. A store fed by a cadence refuses <c>Wait</c>: a slow reader must never stretch
    /// the schedule.
    /// </summary>
    public BoundedChannelFullMode FullMode { get; init; } = BoundedChannelFullMode.DropOldest;

    /// <summary>The ingress gate: a record it answers <see langword="false"/> for is refused at the door (counted).</summary>
    public Func<T, bool>? Admit { get; init; }

    /// <summary>The discard rule, typically staleness: a record it answers <see langword="true"/> for is refused at the door and dropped on the way out (both counted).</summary>
    public Func<T, bool>? Discard { get; init; }

    /// <summary>
    /// How long a record may be held before it is dropped on the way out (counted <c>expired</c>), measured from when it
    /// was stored; <see langword="null"/> for no limit. Zabbix's <c>ProxyOfflineBuffer</c>: the proxy's housekeeper removes
    /// history older than it by <c>write_clock</c>, uploaded or not (<c>housekeeper_proxy.c</c>).
    /// </summary>
    public TimeSpan? MaxAge { get; init; }

    /// <summary>
    /// How many bytes of memory the records waiting in memory may take, by <see cref="SizeOf"/>'s estimate; Zabbix proxy's
    /// <c>ProxyMemoryBufferSize</c>. A memory store that reaches it does what <see cref="FullMode"/> says; a
    /// <see cref="ZabbixHybridStore{T}"/> moves its records to the durable store before it does. The record that reaches it is
    /// still taken. <see langword="null"/>, the default, is no limit for a memory store and
    /// <see cref="DefaultMemoryBufferSize"/> for a hybrid one. A durable store on its own doesn't read it.
    /// </summary>
    public long? MemoryBufferSize { get; init; }

    /// <summary>What a hybrid store keeps in memory unless told otherwise, 16 MiB: what Zabbix's own <c>zabbix_proxy.conf</c> sets.</summary>
    public const long DefaultMemoryBufferSize = 16L * 1024 * 1024;

    /// <summary>
    /// How long a record may wait in a <see cref="ZabbixHybridStore{T}"/>'s memory before the store moves what it holds to the
    /// durable store; Zabbix proxy's <c>ProxyMemoryBufferAge</c>. It's looked at as records are written.
    /// <see langword="null"/>, the default, is no limit. No other store reads it.
    /// </summary>
    public TimeSpan? MemoryBufferAge { get; init; }

    /// <summary>
    /// Estimates the bytes of memory a record takes, for <see cref="MemoryBufferSize"/>. The SDK estimates a
    /// <see cref="ZabbixValue"/> itself; a store of another record that counts bytes needs one.
    /// </summary>
    public Func<T, long>? SizeOf { get; init; }

    /// <summary>The estimate a store counts bytes by.</summary>
    /// <exception cref="ArgumentException">The record isn't a <see cref="ZabbixValue"/> and <see cref="SizeOf"/> is unset.</exception>
    internal Func<T, long> GetSizeEstimate()
        => SizeOf ?? (Func<ZabbixValue, long>)Storage.ZabbixValueSize.Of as Func<T, long>
           ?? throw new ArgumentException($"SizeOf is required to count the bytes of {typeof(T).Name} records: the SDK estimates only a ZabbixValue's.", nameof(SizeOf));
}
