<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Specifications

Behavioral contracts of Community Zabbix. Tutorials teach in order under [the .NET path](../sdk/README.md) and
[the PowerShell path](../powershell/README.md); these pages state exact wire formats, binary layouts, error classifications,
retry guarantees, and concurrency rules.

The key words **MUST**, **MUST NOT**, **REQUIRED**, **SHOULD**, and **MAY** in this folder are to be interpreted as described
in [RFC 2119](https://datatracker.ietf.org/doc/html/rfc2119) and [RFC 8174](https://datatracker.ietf.org/doc/html/rfc8174)
when, and only when, they appear in all capitals.

| Specification | What it defines |
| --- | --- |
| [Wire and API protocols](wire-and-api-protocols.md) | `ZBXD` framing, zlib compression, payload caps, JSON-RPC auth rules, complete `ZabbixApiErrorKind` table, and Connector HTTP NDJSON contract |
| [Storage and durability](storage-and-durability.md) | `ZabbixFileStore` binary segment format (`ZBXSTOR\x01`, `ZBXAGNT\x01`), CRC-32C framing, `ZabbixHybridStore<T>` state machine, outage & restart rules |
| [Resilience and concurrency](resilience-and-concurrency.md) | Retry/idempotency rules, timeout layering, batch deadline ceiling, thread-safety guarantees, and disposal contracts |
| [LINQ query translation](linq-query-translation.md) | Operator translation matrix, compile-time vs run-time rejections, range inclusivity rules, and Native AOT projections |
| [JSON serialization and redaction](json-and-redaction.md) | `ZabbixOptional<T>` 3-state semantics, all 8 `nullable` request fields, special wire encodings, and secret redaction guarantees |
| [Versioning and support policy](versioning-and-support.md) | SemVer 2.0.0 & `PublicAPI` stability rules, pinned Zabbix `7.0`/`7.4`/`8.0` matrix, runtime support, and release artifacts |

## Related references

- [Generator diagnostics](../generator-diagnostics.md) — source generator diagnostics and obsolete-member ids
- [Analyzer diagnostics](../analyzer-diagnostics.md) — compile-time checks: `ZBX2001`–`ZBX2003` read `<ZabbixServerVersion>`, `ZBX2004` and `ZBX2005` need no setting
- [Known limitations](../reference/known-limitations.md) — deliberate boundaries, upstream behaviors, and platform constraints
- [The API model extractor](../../tools/ZabbixApiExtract/README.md) — how `schema/zabbix-api.json` is extracted from pinned Zabbix PHP sources
