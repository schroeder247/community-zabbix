<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# TriageProblems

Lists the open problems of high severity or worse that nobody has acknowledged, most severe first, each with the address of its
page in the web frontend. With `--ack` it acknowledges
them all, with a message, in one call. It starts at
`Problems.ListAsync`, `GetFrontendAsync` with `UriFor`, and `Events.AcknowledgeAsync`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server you may change, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL` and `ZABBIX_API_TOKEN`
  set as [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.
- A problem to list. On a lab, the [LabSetup](../LabSetup/README.md) sample creates a trigger of high severity that fires while
  `app.requests` of `sample-web-01` is over 40, and the [SendValues](../SendValues/README.md) sample sends 42:
  `dotnet run --project samples/LabSetup`, then, ten seconds later, `dotnet run --project samples/SendValues`.

## Run it

```bash
dotnet run --project samples/TriageProblems             # reads only
dotnet run --project samples/TriageProblems -- --ack    # acknowledges what it lists
```

## Expected output

```text
High            581  Many requests on sample-web-01  []
         http://localhost:8080/tr_events.php?triggerid=24567&eventid=581
1 open, unacknowledged problem(s) of high severity or worse at http://localhost:8080/
```

A problem is two lines: its severity, its event id, its name and its tags, then the link to its page. With `--ack`, one more line:

```text
High            581  Many requests on sample-web-01  []
         http://localhost:8080/tr_events.php?triggerid=24567&eventid=581
1 open, unacknowledged problem(s) of high severity or worse at http://localhost:8080/
acknowledged 1
```

A server with no such problem prints the count alone, `0 open, unacknowledged problem(s) …`, and `--ack` then changes nothing.

## On the server

*Monitoring > Problems* shows the problem, and after `--ack` its *Ack* column says *Yes*, with the message "Seen by the on-call
engineer; investigating." in the problem's history. A second run without `--ack` no longer lists it.

## Clean up

An acknowledgement stays in the problem's history. To close the lab's problem, send a value under the trigger's threshold:
`dotnet run --project samples/SendValues -- sample-web-01 app.requests 0`. The LabSetup sample's `--cleanup` deletes the host
and the trigger.

> [!CAUTION]
> With `--ack` this sample acknowledges every problem it lists. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[Read objects](../../docs/sdk/02-api-client.md#read-objects) and
[Link to a page in the web frontend](../../docs/sdk/02-api-client.md#link-to-a-page-in-the-web-frontend) explain what this sample
uses. The [samples](../README.md) list
the others.

Provided "as is", without warranty of any kind: use at your own risk.
