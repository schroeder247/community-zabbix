<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0038. A hybrid store over a file store of our own

- **Status:** Accepted
- **Date:** 2026-12-22

## Context

A proxy's history was either in memory, which a restart loses, or in a database, which every value pays for even when the server
takes it a moment later. Zabbix's proxy has a third mode since 7.0. With `ProxyBufferMode=hybrid` it buffers in memory, changes to its
database when the memory is full or its oldest value is too old (`ProxyMemoryBufferSize`, `ProxyMemoryBufferAge`), saves the memory at a
stop, and changes back once the database is drained. EF Core has no such mode: it is a mapper, and a buffer in front of it is the
application's.

The disk half needs an ordered append, a read from the oldest, and a removal from the oldest. It doesn't need a lookup by key.

## Decision

1. **`ZabbixHybridStore<T>` wraps any `ZabbixPersistentStore<T>`.** It is a store like the others, so the send loop and the proxies don't
   know about it. It spills at three quarters of its memory, so a move starts before a writer has to wait.
2. **One order.** Once it has spilled, every record goes through the durable store until the consumer has caught up. Its sequences are
   its own, because a record handed out from memory has none in the durable store.
   What the consumer had taken from memory and not acknowledged goes into the durable store first, before what is moved (2026-12-25): it is
   the oldest, and saved at a stop instead it came last in the next process.
3. **`ZabbixFileStore` is the default disk half.** It appends checksummed commits to segment files with the BCL's `RandomAccess`, flushes
   each commit, and deletes a segment once all of it is acknowledged.
4. **EF Core stays an option,** through `UseHybridStore(db => …)` in its own package, for values that must be in a database.
5. **A hybrid proxy has no item cap unless one is set.** Its limits are memory, `OfflineBuffer` and the disk, as Zabbix's are. A push agent
   keeps its default cap, because its values have no age limit.
6. **A stop that closes the drain window on a failing attempt returns the batch to the store.** It was dropped as given up (event 3108)
   when the two came together, which lost a batch that a durable store still held.
   Over a durable store the window now ends at the first failing attempt (2026-12-25): waiting out a server that is away gains nothing the
   store doesn't keep, and a container runtime kills after 10 seconds, before a hybrid store has saved its memory.

7. **An active agent has the file and the hybrid store, and no other.** It stores a check's result for an item id, which isn't a
   `ZabbixValue`, so it has files of its own beside the file store's, written by the same engine. It numbers a value when it first sends it
   and not when it stores it: the server takes only ids above the last one of a session, and what an earlier process left goes first.
8. **The PowerShell sessions choose by Zabbix's words.** `-BufferMode Memory|Disk|Hybrid` with `-BufferPath` follows `ProxyBufferMode`.

## What was measured

100,000 values through `ZabbixPersistentStore<T>` over each backend, the median of three runs in one Linux container (.NET 10):

| Backend | Written per second | Drained per second |
| --- | --- | --- |
| The file store | 689,000 | 612,000 |
| FasterLog | 409,000 | 468,000 |
| ZoneTree | 222,000 | 305,000 |
| SQLite, plain SQL | 158,000 | 357,000 |
| SQLite through EF Core | 22,000 | 219,000 |

The number of flushes to disk was checked for every backend but FasterLog, whose figure may be flattered. Each backend was killed three
times while it wrote, and every value it had confirmed was there afterwards. A power cut was not tested. The figures compare the
backends on one machine; they aren't a promise for another.

The hybrid store over the file store took 20,000 values, which fit in its memory, without touching the disk, and handed them out at some
2,700,000 a second. It took 100,000, which don't fit, at some 500,000 a second. Killed three times while it wrote with no consumer, it had
lost some 49,000 of 500,000 values each time, which is what 16 MiB held, and kept the rest.

## Alternatives considered

- **ZoneTree**, an LSM tree in C#: sound, but it's ordered by key, which a queue doesn't use, it was slower here, and it brings
  three packages with it.
- **FasterLog**: its repository says it's no longer actively maintained.
- **`DataTable` or another in-memory table**: it has no durability, so it replaces the memory half, where a queue is smaller and faster.
- **SQLite as the default**: a native library in a package that has none.

## Consequences

- A trapper over a hybrid store answers `processed` for a value that only memory holds. Zabbix's proxy does the same in this mode.
- The file format is the SDK's to keep: a segment starts with a version, and a store refuses a version it doesn't know.
