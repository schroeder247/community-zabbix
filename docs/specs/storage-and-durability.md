<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Storage and durability

- **Applies to:** `Community.Zabbix.Agent`, `Community.Zabbix.Proxy`, `Community.Zabbix.Agent.Storage.EntityFrameworkCore`
- **Sources of truth:** [ZabbixSegmentFormat.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Agent/Storage/ZabbixSegmentFormat.cs), [ZabbixValueSegment.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Agent/Storage/ZabbixValueSegment.cs), [ZabbixAgentDataSegment.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Agent/Storage/ZabbixAgentDataSegment.cs), [ZabbixHybridStore.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Agent/ZabbixHybridStore.cs), [ADR 0038](../adr/0038-hybrid-store.md)

The key words **MUST**, **MUST NOT**, **REQUIRED**, **SHOULD**, and **MAY** in this document are to be interpreted as described in RFC 2119 and RFC 8174 when, and only when, they appear in all capitals.

## 1. `ZabbixFileStore` binary segment format

The segment layout is internal: it isn't a public format and may change between versions. Read a store through the library, never by parsing its files.

All integers are **little-endian**. Each segment file begins with an 8-byte format signature followed by zero or more self-contained frames.

### File signatures

| Store | 8-byte signature (hex / ASCII) | Contents |
| --- | --- | --- |
| Value store ([ZabbixValueSegment.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Agent/Storage/ZabbixValueSegment.cs)) | `ZBXSTOR\x01` | `ZabbixValue` records for push agents and proxies |
| Active-agent store ([ZabbixAgentDataSegment.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Agent/Storage/ZabbixAgentDataSegment.cs)) | `ZBXAGNT\x01` | Active-check results keyed by item id |

Readers **MUST** refuse any file carrying an unrecognized signature or version byte.

### Frame layout

| Offset | Size | Field | Meaning |
| --- | --- | --- | --- |
| `0` | 4 bytes | `bodyLength` (`int32`) | Byte length of `body` (values `< 13` are invalid / trailing zero holes) |
| `4` | 4 bytes | `crc32c` (`uint32`) | CRC-32C checksum computed over `body` |
| `8` | `bodyLength` bytes | `body` | Append frame (kind `1`) or Remove frame (kind `2`) |

### Frame bodies

**Append frame (`kind = 1`, 13-byte header):**

| Offset in `body` | Size | Field | Meaning |
| --- | --- | --- | --- |
| `0` | 1 byte | `kind` | `1` (Append) |
| `1` | 8 bytes | `firstSequence` (`int64`) | Sequence number of the first record in this commit |
| `9` | 4 bytes | `count` (`int32`) | Number of records following; sequences increment by 1 |
| `13..` | variable | `records[]` | Repeated `count` times: `recordLength(int32)` + `utcTicks(int64)` + serialized payload |

**Remove frame (`kind = 2`, 17 bytes fixed):**

| Offset in `body` | Size | Field | Meaning |
| --- | --- | --- | --- |
| `0` | 1 byte | `kind` | `2` (Remove) |
| `1` | 8 bytes | `firstSequence` (`int64`) | First acknowledged sequence number |
| `9` | 8 bytes | `lastSequence` (`int64`) | Last acknowledged sequence number (inclusive) |

### Durability and recovery invariants

- Each commit is written as **one complete append frame** and flushed to disk before it is confirmed to its writer.
- Remove frames are written without a flush of their own; the next append's flush covers them. A power loss can undo an
  acknowledgement, and the value is then sent again.
- On recovery, a frame is accepted only if `crc32c` matches `body` and `kind` is valid (`1`, or `2` with `body.Length == 17`). A frame that fails is never partially applied.
- In the **newest** file, what follows the last whole frame is cut off. No other file is truncated. In any file, a damaged frame
  is skipped when its length still leads to the next frame; when it doesn't, the rest of that file is skipped. Both are logged
  (event 2001).
- Segment files are deleted **oldest first**, each once every sequence in it has been removed. A file that still holds a needed
  value keeps every later file too, and the newest file is never deleted.
- File-store durability guarantees survival across process crashes and restarts; unbuffered power loss depends on OS/filesystem flush behavior and was not tested ([ADR 0038](../adr/0038-hybrid-store.md)).

## 2. `ZabbixHybridStore<T>` state machine and ordering

`ZabbixHybridStore<T>` fronts any `ZabbixPersistentStore<T>` (default: `ZabbixFileStore`; optional: EF Core via `UseHybridStore`).

```mermaid
stateDiagram-v2
    [*] --> Opening : "Starts spilled"
    Opening --> InMemory : "Durable store open and empty"
    Opening --> Draining : "Earlier process left records"
    InMemory --> Spilling : "Memory ≥ 75% OR oldest > MemoryBufferAge"
    Spilling --> Durable : "In-flight unacked flushed first, then queued memory"
    Durable --> Draining : "All new writes go to disk while backlog clears"
    Draining --> InMemory : "Durable backlog handed out, memory < 37.5%"
    InMemory --> Durable : "Graceful stop saves memory to disk"
```

### Start and return to memory

The store starts spilled (`IsSpilled` is `true`) and runs in memory only once the durable store is open and found empty. Records an
earlier process left go to the consumer first.

A spilled store returns to memory when all of these hold:

- The durable store is open, and every record in it has been handed to the consumer. Handed-out records don't need to be
  acknowledged yet.
- The records waiting in memory take less than half of the spill threshold (37.5% of `MemoryBufferSize`), so a store near its limit
  doesn't switch back and forth. A store that is still starting, with nothing to drain, skips this condition.
- No move from memory to the durable store is under way.

### Ordering invariants

1. **Spill threshold:** Spilling begins at **75%** of configured memory capacity (or when the oldest buffered value is older than `MemoryBufferAge`, strictly; the age is checked as each record is written) so transitions begin before writers block.
2. **Single FIFO order:** Once spilled, **every** subsequent write **MUST** go through the durable store until the consumer has drained it and caught up.
3. **In-flight priority:** Memory records already leased to a consumer but not yet acknowledged **MUST** be written to the durable store *before* remaining queued memory records, preserving oldest-first order across restarts.
4. **Unified sequences:** Sequence numbers are owned by the hybrid wrapper because in-memory records have no durable-store sequence before spilling.
5. **Ack semantics:** A trapper backed by a hybrid store answers `processed` for values currently held in memory, matching Zabbix proxy hybrid mode.

## 3. Shutdown and active-agent numbering contract

- **Fast fail on outage shutdown:** Over a durable store, a failing send attempt during graceful shutdown ends the drain window immediately instead of waiting out retries. This keeps shutdown inside standard container termination budgets (e.g., 10 s `SIGTERM`) so the hybrid store finishes saving memory to disk.
- **Unacknowledged batch return:** If the drain window closes during a failing attempt, the in-flight batch is returned to the store rather than dropped.
- **Active-agent ID assignment:** An active agent assigns each check result's monotonic value ID **when sending**, not when enqueueing. Because Zabbix accepts only IDs above the last value ID of a session, recovered values from an earlier process are sent first with valid advancing IDs.
