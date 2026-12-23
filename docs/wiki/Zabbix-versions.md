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

## What changes in 8.0

| On 8.0 | What to do |
| --- | --- |
| A trapper item you create through the API accepts values only from localhost. | Set `-TrapperHosts`, or `TrapperHosts` in C#. |
| An empty list of allowed hosts denies every sender. On 7.0 and 7.4 it admits every sender. | Name the senders. |
| `host.massupdate` and most `hostinterface` methods are gone. | Nothing: the SDK uses the methods 8.0 kept. A call that reads before it writes isn't atomic. |
| The APM objects are new. | Use the SDK's clients, or `Get-ZbxApmTrace` and the other `Get-ZbxApm` commands. |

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
