<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Zabbix versions

One package and one module work with Zabbix 7.0, 7.4 and 8.0. The client reads the server's version, and refuses a method or
field that version doesn't have before it sends anything.

| | 7.0 LTS | 7.4 | 8.0 |
| --- | :---: | :---: | :---: |
| Supported | ✅ | ✅ | ✅ |
| Tested against | 7.0.33 | 7.4.17 | 8.0.1 |

Older servers aren't supported.

## What changes in 7.4

| On 7.4 | What to do |
| --- | --- |
| `discoveryruleprototype` is new (nested low-level discovery). | Use the SDK's discovery-rule prototype client, or `Get-ZbxDiscoveryRulePrototype`. |
| `ZabbixItemType.Nested` is added. | Available on 7.4 and 8.0 servers only. |
| `discoveryrule.copy` is removed. | Read and recreate the discovery rule, or move it via configuration export/import. |
| `selectDiscoveries` on hosts and templates is deprecated. | Use `SelectDiscoveryRules` on 7.4 and later. |
| `selectHostDiscovery`, `selectItemDiscovery`, `selectTriggerDiscovery`, `selectGraphDiscovery` and `selectGroupDiscoveries` are deprecated. | Use `SelectDiscoveryData` on 7.4 and later. |
| Names 7.0 deprecated are refused, such as `selectGroups`, a maintenance's `groupids` and `hostids`, and a user group's `rights` and `userids`. | Use the members that replace them. The compiler warns with `ZBX1001` where a member is marked deprecated. |

## What changes in 8.0

| On 8.0 | What to do |
| --- | --- |
| A trapper item you create through the API accepts values only from localhost. | Set `-TrapperHosts`, or `TrapperHosts` in C#. |
| An empty list of allowed hosts denies every sender. On 7.0 and 7.4 it admits every sender. | Name the senders. |
| `host.massupdate`, `hostgroup.massupdate`, `template.massupdate`, `templategroup.massupdate` and every `hostinterface` method but `hostinterface.get` are gone. | Nothing: the SDK uses the methods 8.0 kept. A call that reads before it writes isn't atomic. |
| `ceprule`, `device`, `serverinfo`, and the APM objects (`apmlog`, `apmmetric`, `apmspan`, `apmtrace`) are new. | Use the SDK's clients, or the matching `Get-Zbx*` commands. `serverinfo.get` has no command: call it with `Invoke-ZbxApi`. |
| `history.get` takes `maxValueSize`, for binary and JSON history only. Unset, it cuts a value at 64 KiB. | Set `MaxValueSize` to a length up to 128 MiB, or to `ZabbixOptional<int>.Null` for the whole value. |
| `ZabbixItemType.TelemetryQuery` and `ZabbixMediaTypeKind.Push` are new. | Available on 8.0 servers only. |
| `apiinfo.version` and `serverinfo.get` accept an optional `Authorization: Bearer` header. | Older servers refuse an authorization header on unauthenticated methods. |
| `triggers.opdata` and `role_rule.value_str` grew from 255 characters (7.0/7.4) to 2048 characters. | Keep values ≤ 255 characters when targeting 7.0 or 7.4 servers. |

Set `<ZabbixServerVersion>` in a `.csproj` to catch version-gated members at compile time: see [Analyzer diagnostics](../analyzer-diagnostics.md).

## Check from code

```powershell
(Get-ZbxApiInfo).Version
```

```csharp
Version version = await zabbix.GetApiVersionAsync();
bool hasRules = ZabbixApiMethods.Supports(ZabbixApiMethod.CepRuleGet, version);
```

A call the version lacks throws `ZabbixVersionException`, which names the replacement where there is one.

## Runtimes

| Runtime | Supported |
| --- | --- |
| .NET 10 and .NET 11 | ✅ |
| PowerShell 7.6 and 7.7, on Windows, macOS and Linux | ✅ |
| Windows PowerShell 5.1 | ❌ |

More: [Supported versions](../start/install.md#supported-versions) · [Known limitations](../reference/known-limitations.md)
