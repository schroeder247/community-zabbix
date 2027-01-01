<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Wire and API protocols

- **Applies to:** `Community.Zabbix.Abstractions`, `Community.Zabbix.Api`, `Community.Zabbix.Sdk`, `Community.Zabbix.Wire`, `Community.Zabbix.Proxy`
- **Zabbix versions:** `7.0.33`, `7.4.17`, `8.0.1`
- **Sources of truth:** [ZabbixHeader.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Wire/Protocol/ZabbixHeader.cs), [ZabbixApiErrorKind.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Abstractions/ZabbixApiErrorKind.cs), [ZabbixHttp.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Sdk/ZabbixHttp.cs), [ZabbixConnectorEndpoint.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Proxy/Connector/ZabbixConnectorEndpoint.cs)

The key words **MUST**, **MUST NOT**, **REQUIRED**, **SHOULD**, and **MAY** in this document are to be interpreted as described in RFC 2119 and RFC 8174 when, and only when, they appear in all capitals.

## 1. Zabbix wire protocol (`ZBXD`) framing

All integers in `ZBXD` headers are unsigned **little-endian**.

### Header layouts

| Offset (small) | Offset (large) | Size | Field | Value / meaning |
| --- | --- | --- | --- | --- |
| `0..3` | `0..3` | 4 bytes | Magic | ASCII `"ZBXD"` (`0x5A 0x42 0x58 0x44`) |
| `4` | `4` | 1 byte | Flags | Bitmask (table below) |
| `5..8` | `5..12` | 4 / 8 bytes | Data length | Payload byte length on the wire (compressed size when `0x02` is set) |
| `9..12` | `13..20` | 4 / 8 bytes | Reserved | Uncompressed payload length when `0x02` is set; `0` otherwise |
| **13 bytes** | **21 bytes** | | **Total header** | Followed immediately by `Data length` payload bytes |

### Flag bits

| Bit | Mask | Name | Rule |
| --- | --- | --- | --- |
| 0 | `0x01` | Protocol | **MUST** be set on standard Zabbix frames |
| 1 | `0x02` | Compressed | Payload is a complete RFC 1950 zlib stream; `Reserved` holds the exact uncompressed byte count |
| 2 | `0x04` | Large | Header uses 21 bytes with 64-bit length and reserved fields |

### Compression and payload caps

- **Outbound compression:** The writer compresses a payload only when zlib makes it strictly smaller than the raw bytes; payloads no longer than the 6-byte zlib overhead (2-byte header + 4-byte Adler-32) are sent uncompressed.
- **Inbound inflation:** Inflating a compressed payload **MUST** produce *exactly* `Reserved` bytes. A stream that inflates to fewer or more bytes, and one cut short before its last block or checksum, **MUST** be rejected with `InvalidDataException`. Bytes inside the payload after the zlib stream's end are ignored, as zlib's `uncompress()` ignores them.
- **Payload caps:**

| Context | Effective limit | Notes |
| --- | --- | --- |
| Default client / listener read (`ZabbixConnectionOptions.DefaultMaxPayloadBytes`) | **16 MiB** (`16,777,216` bytes) | Guards embedded applications against oversized peer declarations |
| Upstream normal daemon cap (`MaxPayload` in [ZabbixHeader.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Wire/Protocol/ZabbixHeader.cs)) | **1 GiB** (`1,073,741,824` bytes) | Opt-in via `ZabbixConnectionOptions.MaxPayloadBytes` |
| Upstream large-frame cap (`MaxLargePayload` in [ZabbixHeader.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Wire/Protocol/ZabbixHeader.cs)) | **16 GiB** (`17,179,869,184` bytes) | Theoretical upstream limit |
| **Hard SDK single-frame ceiling (`MaxFramePayload` in [ZabbixHeader.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Wire/Protocol/ZabbixHeader.cs))** | **2,147,483,591 bytes** (`Array.MaxLength`, `0x7FFFFFC7`) | Every received frame is materialized into one managed array, so `Array.MaxLength` caps even `AcceptLargeReplies` |

## 2. JSON-RPC 2.0 API transport and authentication

- **Endpoint:** `POST` to `api_jsonrpc.php` with `Content-Type: application/json-rpc`.
- **Credential stripping:** Any user info embedded in the configured URI (`https://user:pass@host/...`) is stripped before storing, logging, or tracing (see [ZabbixHttp.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Sdk/ZabbixHttp.cs)).
- **`User-Agent`:** Optional application token followed by `Community.Zabbix/<version> (.NET <major.minor.patch>; <platform>)`.
- **Bearer header rule:** Authenticated calls send `Authorization: Bearer <token>`. The deprecated JSON body `auth` property **MUST NOT** be sent.
- **Unauthenticated methods (from `schema/zabbix-api.json`):**

| Method | Versions | Bearer header behavior |
| --- | --- | --- |
| `apiinfo.version` | `7.0`, `7.4`, `8.0` | `7.0`/`7.4` refuse `Authorization`; `8.0` accepts it optionally |
| `user.login` | `7.0`, `7.4`, `8.0` | **MUST** be called without `Authorization` |
| `user.checkauthentication` | `7.0`, `7.4`, `8.0` | **MUST** be called without `Authorization` |
| `serverinfo.get` | `8.0` only | Accepts an optional `Authorization` header |
| `device.onboard` | `8.0` only | Called without `Authorization` |

## 3. `ZabbixApiErrorKind` classification contract

In API mode, Zabbix initializes the `en_us` locale before serving requests (`ZBase.php`), so `error.data` prefixes are always English. `ZabbixApiErrorKind` classifies JSON-RPC error objects (`code` + prefix of `data`) deterministically:

The code column names the code the server sends with each prefix. The SDK reads a prefix listed with `-32602` or `-32500` under either of the two.

| `ZabbixApiErrorKind` | JSON-RPC code | Prefix / condition | Retryable? | Notes |
| --- | :---: | --- | :---: | --- |
| `Unknown` | `0` / other | Built without server error, or unknown code | No | Fallback classification |
| `Validation` | `-32700`, `-32600`, `-32602`, `-32500` | Malformed request or unmatched `-32602`/`-32500` | No | Caller must fix request payload |
| `NotAuthorized` | `-32602` | `Not authorized.` | No | Missing credential, or unknown/disabled **64-char API token** (or disabled user group) |
| `SessionTerminated` | `-32602` | `Session terminated, re-login, please.` | Re-login only | Expired/unknown session ID (any credential length **≠ 64 chars** hits this path) |
| `TokenExpired` | `-32500` | `API token expired.` | No | Token expiry passed; cannot be refreshed by client |
| `LoginFailed` | `-32500` / `-32602` | `Incorrect user name or password...`, `Authentication failed:`, or `No permissions for system access.` | No | Retrying immediately extends account lockouts |
| `Permission` | `-32500` | `No permissions to call "` or `You do not have permission to perform this operation.` | No | User role forbids the API method |
| `PermissionOrNotFound` | `-32500` | `No permissions to referred object or it does not exist!` | No | For a Super admin, always means the object does not exist |
| `MethodNotFound` | `-32601` | `Incorrect API "` / `Incorrect method "` | No | Method missing on connected server version |
| `AuthorizationHeaderRefused` | `-32602` | `The "x.y" method must be called without authorization header.` | No | Caller defect: sent `Authorization` to an unauthenticated method |
| `Transient` | `-32603` | Any uncaught frontend throwable (incl. unreachable DB at start-up; HTTP 200) | Reads only | Safe to retry idempotent reads |
| `Database` | `-32500` | `Database error occurred.` / `System error occurred.` | No | SQL statement failed and rolled back; check server log |

## 4. Connector HTTP NDJSON endpoint contract

[ZabbixConnectorEndpoint.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Proxy/Connector/ZabbixConnectorEndpoint.cs) implements the outbound Zabbix connector receiver as an AOT-safe `RequestDelegate`.

### Admission (fail-closed)

An endpoint **MUST** configure at least one of `BearerToken`, `AllowedPeers`, or explicit `AllowAnonymous = true`; otherwise startup/construction fails. Bearer tokens are hashed with SHA-256 and compared via `CryptographicOperations.FixedTimeEquals` to prevent timing leaks of token bytes or length.

### HTTP request/response contract

| Condition | HTTP status | Headers / body |
| --- | :---: | --- |
| Peer IP not in `AllowedPeers` | `403 Forbidden` | JSON error object |
| Missing or invalid `Authorization: Bearer <token>` | `401 Unauthorized` | `WWW-Authenticate: Bearer` + JSON error object |
| Malformed JSON line in NDJSON body | `400 Bad Request` | JSON error object naming parser failure |
| Downstream channel/handler signals unavailability | `503 Service Unavailable` | JSON error object; server retries delivery |
| Every NDJSON record parsed and delivered | `200 OK` | Empty body |

The endpoint reads and parses the entire NDJSON request body before invoking delivery so a malformed later line rejects the batch cleanly with `400 Bad Request`.

### What the endpoint leaves to the host

- **`Content-Type` isn't checked.** A body of any declared type is read as NDJSON, and one that isn't NDJSON is answered `400 Bad Request`.
- **The whole request is held in memory.** Every record of the body is parsed into a list before the first is delivered. The
  endpoint sets no size limit of its own, so the web server's request body limit is the bound.
- **Nothing is decompressed.** The endpoint doesn't read `Content-Encoding`, so a compressed body fails to parse and is answered
  `400 Bad Request`, unless the application decompresses requests before the endpoint runs.
