<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# JSON serialization, optional fields, and secret redaction

- **Applies to:** `Community.Zabbix.Abstractions`, `Community.Zabbix.Api`, `Community.Zabbix.Sdk`, PowerShell modules
- **Sources of truth:** [ZabbixOptional.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Api/ZabbixOptional.cs), [ZabbixDateConverter.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Api/ZabbixDateConverter.cs), [ZabbixJson.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Sdk/ZabbixJson.cs), `schema/zabbix-api.json`

The key words **MUST**, **MUST NOT**, **REQUIRED**, **SHOULD**, and **MAY** in this document are to be interpreted as described in RFC 2119 and RFC 8174 when, and only when, they appear in all capitals.

## 1. `ZabbixOptional<T>` 3-state contract

Some Zabbix API fields treat *omitted* ("keep current value / use default") differently from an explicit JSON `null` ("clear / never / unlimited"). Those fields use `ZabbixOptional<T>`:

| State | How to construct | JSON emitted | Meaning |
| --- | --- | --- | --- |
| `Absent` | `default` / `ZabbixOptional<T>.Absent` | Property omitted | Leave unchanged or use server default |
| `Null` | `ZabbixOptional<T>.Null` | `null`; `0` for an instant (`clockornone`); `""` for a report's date (`date`) | Explicitly clear / set to "never" / unlimited |
| `Value` | Implicit from value `v` or `FromNullable(v)` | Serialized value `v` | Set to `v` |

> [!WARNING]
> Passing `(T?)null` through `FromNullable(null)` produces **`Absent`**, *not* **`Null`**. Always write `ZabbixOptional<T>.Null` explicitly when sending JSON `null`.

### All 8 `nullable` request fields (from `schema/zabbix-api.json`)

| Request type | Property (wire name) | Kind | Version |
| --- | --- | --- | --- |
| `ZabbixEventAcknowledgeRequest` | `SuppressUntil` (`suppress_until`) | `clockornone` | `7.0`–`8.0` |
| `ZabbixHistoryGetParameters` | `MaxValueSize` (`maxValueSize`) | `int` | `8.0` only |
| `ZabbixReportCreateRequest` | `ActiveSince` (`active_since`) | `date` | `7.0`–`8.0` |
| `ZabbixReportCreateRequest` | `ActiveTill` (`active_till`) | `date` | `7.0`–`8.0` |
| `ZabbixReportUpdateRequest` | `ActiveSince` (`active_since`) | `date` | `7.0`–`8.0` |
| `ZabbixReportUpdateRequest` | `ActiveTill` (`active_till`) | `date` | `7.0`–`8.0` |
| `ZabbixTokenCreateRequest` | `ExpiresAt` (`expires_at`) | `clockornone` | `7.0`–`8.0` |
| `ZabbixTokenUpdateRequest` | `ExpiresAt` (`expires_at`) | `clockornone` | `7.0`–`8.0` |

## 2. Special wire encodings

- **`clockornone`:** Unix epoch integer where Zabbix encodes "never" or "not yet" as `0`. Reads deserialize `0` as `null` (`DateTimeOffset?`); requests marked `nullable` serialize `ZabbixOptional<DateTimeOffset>.Null` as `0`.
- **`date`:** A report's `active_since` and `active_till`, written `YYYY-MM-DD`. `ZabbixOptional<DateOnly>.Null` serializes as the empty string, which Zabbix takes as no date; it refuses `null` there. Reads deserialize the empty string and `null` as no date.
- **`presence` flags:** `.get` options that Zabbix checks only with `!is_null($options[...])` (so sending `false` still enables them) are emitted on the wire **only when `true`**.
- **Macro-capable scalars:** `ZabbixDuration`, `ZabbixInterval`, and `ZabbixPort` preserve Zabbix text representations (such as `"1m"`, `"60s"`, `"{$PORT}"`) without normalizing `"60s"` to `"1m"`, matching server storage.
- **Unknown/forward fields (`AdditionalFields`):** Generated records round-trip unrecognized JSON properties through `AdditionalFields` (`IDictionary<string, JsonElement>?`).
- **Immutability caveat:** Generated records compare list/dictionary/JSON members by content; callers **MUST NOT** mutate a collection instance after passing it to an `IReadOnlyList<T>` property.

## 3. Secret masking and export redaction contract

- **Runtime masking (`[ZabbixSecret]`):** Fields flagged as masked in Zabbix's `CAudit::MASKED_PATHS` or classified as secrets (passwords, passphrases, PSKs and identities, client secrets, private keys, tokens) carry `[ZabbixSecret]` and **MUST** render as `***` in record `ToString()` output.
- **Write-only secrets:** A secret column excluded from `.get` output (such as a host's `tls_psk`) is never returned by the server. Secret user macros are likewise write-only via the API.
- **PowerShell configuration export redaction:** `Export-ZbxConfiguration` and `Compare-ZbxConfiguration` redact every schema-marked secret field plus webhook parameters, HTTP headers, and text macro values whose name ends in a secret word (e.g., `*_token`, `api_key`, `password`, `Authorization`).
- **YAML flow-collection safety:** Block-structured YAML is required for redaction; secret fields inside inline flow collections (such as `{password: value}`) **MUST** be refused rather than emitted unredacted.
- **Caller responsibility:** Secrets embedded inside arbitrary script bodies, URLs, or custom names that do not match the secret rules are written as returned by the server—store them in secret user macros or an external vault instead.
