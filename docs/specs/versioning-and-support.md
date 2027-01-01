<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Versioning, compatibility, and support policy

- **Applies to:** All 11 NuGet packages and 3 PowerShell modules
- **Sources of truth:** [tools/zabbix-sources.lock](https://github.com/schroeder247/community-zabbix/blob/main/tools/zabbix-sources.lock), [global.json](https://github.com/schroeder247/community-zabbix/blob/main/global.json), [analyzer-diagnostics.md](../analyzer-diagnostics.md), [SECURITY.md](../../SECURITY.md)

The key words **MUST**, **MUST NOT**, **REQUIRED**, **SHOULD**, and **MAY** in this document are to be interpreted as described in RFC 2119 and RFC 8174 when, and only when, they appear in all capitals.

## 1. Package versioning and public API stability

- All 11 NuGet packages and 3 PowerShell modules share **one synchronized version** per release (`SemVer 2.0.0`).
- A release candidate may still change the public surface before `1.0.0`; the [changelog](../../CHANGELOG.md) names each change.
  Until `1.0.0` ships, every public member is declared in `PublicAPI.Unshipped.txt` and `PublicAPI.Shipped.txt` is empty.
- From `1.0.0` onward:
  - Every public member **MUST** be tracked in `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt`.
  - Breaking public API changes **MUST** require a major version bump and be checked by `ApiCompat`.
  - Sibling packages depend on one another at **exact version equality**.

## 2. Supported Zabbix server matrix

The API model in `schema/zabbix-api.json` is extracted deterministically from pinned upstream commits in `tools/zabbix-sources.lock`:

| Zabbix line | Status | Pinned source tag | Notes |
| --- | :---: | :---: | --- |
| **7.0 LTS** | Supported | `7.0.33` | Minimum supported version |
| **7.4** | Supported | `7.4.17` | Adds `discoveryruleprototype`, `ZabbixItemType.Nested`; removes `discoveryrule.copy` |
| **8.0** | Supported | `8.0.1` | Adds `ceprule`, `device`, `serverinfo`, APM objects, `ZabbixItemType.TelemetryQuery`, `ZabbixMediaTypeKind.Push` |
| < 7.0 | **Unsupported** | — | Not modeled or tested |

### Version gating guarantees

- **Run time:** Clients read the connected server's version and **MUST** throw `ZabbixVersionException` *before sending* any method, `.get` option, or refused request field unavailable on that version, with two exceptions:
  - **Emulated methods.** `host.massupdate`, `hostgroup.massupdate`, `template.massupdate`, `templategroup.massupdate` and the
    `hostinterface` writes, which 8.0 removed, run there through the methods 8.0 kept. The emulations
    [aren't atomic](../reference/known-limitations.md#behaviour).
  - **Raw calls.** `ZabbixClient.SendAsync` gates nothing: it sends what you give it, and the server answers.
- **Compile time:** Setting `<ZabbixServerVersion>` (e.g., `7.0`) enables [ZBX2001–ZBX2003](../analyzer-diagnostics.md) to warn at build time on version-gated members.

## 3. Supported runtimes

| Runtime | Support | Notes |
| --- | :---: | --- |
| **.NET 10** (`net10.0`) | Supported | Multi-targeted in every library package |
| **.NET 11** (`net11.0`) | Supported | Multi-targeted in every library package; zero-alloc frame compression fast path |
| **PowerShell 7.6 & 7.7** | Supported | Windows, macOS, and Linux |
| **Windows PowerShell 5.1** | **Unsupported** | Not supported |

## 4. Release artifacts and supply-chain status

Each GitHub release ships the 11 `.nupkg` packages, matching `.snupkg` symbol packages, SPDX 2.2 `.spdx.json` SBOMs, the 3 PowerShell module `.zip` archives, and the Zabbix templates (`template_*.yaml`).

See [SECURITY.md](../../SECURITY.md) and [LEGAL.md](../LEGAL.md) for vulnerability reporting, TLS limitations, [package identity and signatures](../../SECURITY.md#who-published-a-package), and license terms.
