<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ClientTests

Tests of code that uses the SDK, with no Zabbix server and no mocking library: the API client faked by subclass and over `FakeZabbixApi` (Community.Zabbix.Testing), the wire client over an exchange, and a push agent against `FakeZabbixServer` (Community.Zabbix.Testing.Server) and a loopback listener on a fake clock, its logs and meters read by the test. See [Test code that uses the SDK](../../docs/sdk/16-testing.md).

| Shows | Starts at | Needs |
| --- | --- | --- |
| Tests of code that uses the SDK, with no Zabbix server and no mocking library: the API client faked by subclass and over `FakeZabbixApi` (Community.Zabbix.Testing), the wire client over an exchange, and a push agent against `FakeZabbixServer` (Community.Zabbix.Testing.Server) and a loopback listener on a fake clock, its logs and meters read by the test. See [Test code that uses the SDK](../../docs/sdk/16-testing.md) | `FakeZabbixApi`, `FakeZabbixServer`, `UseFakeApi` | Nothing: `dotnet test --project samples/ClientTests` |

## Run it

From the repository root:

```bash
dotnet test --project samples/ClientTests
```

## Read next

[Test code that uses the SDK](../../docs/sdk/16-testing.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
