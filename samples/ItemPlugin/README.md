<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ItemPlugin

A plugin an agent loads from a folder, and the provider inside it.

| Shows | Starts at | Needs |
| --- | --- | --- |
| A plugin an agent loads from a folder, and the provider inside it | `ZabbixPluginEntry` | An agent to load it |

## Run it

This is a library, not a program: an agent loads it from its plugins folder. Build it, and point an agent's plugin folder at the output:

```bash
dotnet build samples/ItemPlugin
```

## Read next

[Plugins](../../docs/sdk/08-custom-items.md#load-keys-from-plugins) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
