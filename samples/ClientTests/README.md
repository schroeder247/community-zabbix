<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ClientTests

Tests of code that uses the SDK, with no Zabbix server and no mocking library. `FakeClientTests` fakes the API client by
subclass and over `FakeZabbixApi` (Community.Zabbix.Testing), `HttpReplyTests` answers the client's HTTP requests with canned
replies, `WireExchangeTests` runs the wire client over an exchange, and `AgentTests` runs a push agent against
`FakeZabbixServer` (Community.Zabbix.Testing.Server) and a loopback listener on a fake clock, and reads its logs and meters.
`HostReport.cs` is the code under test.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- No Zabbix server.

## Run it

```bash
dotnet test --project samples/ClientTests
```

## Expected output

```text
Test run summary: Passed!
  total: 8
  failed: 0
  succeeded: 8
  skipped: 0
  duration: 2s 155ms
```

## On the server

Nothing: the tests connect to no server. The fakes answer in the process.

## Clean up

Nothing to clean up.

## Read next

[16. Test code that uses the SDK](../../docs/sdk/16-testing.md) explains what this sample uses. The [samples](../README.md) list
the others.

Provided "as is", without warranty of any kind: use at your own risk.
