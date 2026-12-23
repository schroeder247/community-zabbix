<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ADR 0032 prototype

A standalone sketch of the typed query in [ADR 0032](../0032-typed-linq-query.md). It isn't part of `Zabbix.slnx`: it
turns off the repository's build props, so it builds on any .NET 8 SDK or later.

| File | What it holds |
| --- | --- |
| `Conditions.cs` | The conditions `Where` returns, the filter and search fields, and the checks that run at `Where` |
| `Parameters.cs` | A get's own parameters: ranges, lists, values, flags, switches and tags |
| `Query.cs` | The query: LINQ's method names, `Select`'s `output`, and the lowering to one request |
| `Generated.Host.cs`, `Generated.Event.cs` | What the generator would emit for `host.get`, `event.get` and `alert.get` |
| `Program.cs` | Sample queries, and the lines that must not compile |
| `map_gets.py`, [MAPPING.md](MAPPING.md) | Every parameter of every get, and what it becomes |

```shell
dotnet run                                    # prints the request each sample sends
dotnet build -p:DefineConstants=SHOW_ERRORS   # shows the compile errors for what Zabbix can't do
python3 map_gets.py ../../../schema/zabbix-api.json > MAPPING.md
```
