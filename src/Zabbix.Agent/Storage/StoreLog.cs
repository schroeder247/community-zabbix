// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Storage;

/// <summary>
/// The store layer's log events. Ids 2000–2099 are the backend,
/// 2100–2199 what the store did not keep.
/// </summary>
internal static partial class StoreLog
{
    /// <summary>The store's backend failed; the consumer sees the exception.</summary>
    [LoggerMessage(EventId = 2000, Level = LogLevel.Error, Message = "Store {Store}: the backend failed; the consumer sees the fault")]
    public static partial void StoragePumpFaulted(ILogger logger, string store, Exception exception);

    /// <summary>
    /// A file store found bytes that are no whole commit: what a crash cut short at the end of the newest file, or damage.
    /// The rest of the file is kept.
    /// </summary>
    [LoggerMessage(EventId = 2001, Level = LogLevel.Warning, Message = "Store {Store}: passed over {Bytes} byte(s) of {File} that are not a whole commit")]
    public static partial void SegmentDamaged(ILogger logger, string store, string file, long bytes);

    /// <summary>A hybrid store's memory is nearly full or its oldest record too old: records go through the durable store from here on.</summary>
    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Store {Store}: moving {Records} record(s) from memory to the durable store")]
    public static partial void StorageSpilled(ILogger logger, string store, int records);

    /// <summary>A hybrid store's consumer has caught up with the durable store: records stay in memory again.</summary>
    [LoggerMessage(EventId = 2003, Level = LogLevel.Information, Message = "Store {Store}: the durable store is drained, back to memory")]
    public static partial void StorageReturned(ILogger logger, string store);

    /// <summary>A hybrid store was disposed and couldn't commit what memory held: it's lost.</summary>
    [LoggerMessage(EventId = 2004, Level = LogLevel.Error, Message = "Store {Store}: {Records} record(s) held in memory could not be saved and are lost")]
    public static partial void StorageNotSaved(ILogger logger, string store, int records);

    /// <summary>
    /// A store is not keeping records: logged at the 1st, 10th, 100th, … drop of each reason, so a steady loss is visible
    /// without a line per record. The exact count is the <c>zabbix.store.dropped</c> counter.
    /// </summary>
    [LoggerMessage(EventId = 2100, Level = LogLevel.Warning, Message = "Store {Store} has dropped {Dropped} record(s) ({Reason})")]
    public static partial void StorageDropping(ILogger logger, string store, string reason, long dropped);
}
