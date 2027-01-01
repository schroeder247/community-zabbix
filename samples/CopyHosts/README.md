<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# CopyHosts

Copies the [LabSetup](../LabSetup/README.md) sample's hosts on the same server, each under its name with `-copy`, and stores two
values for a copy. It shows the calls for work on many objects: `Hosts.EnumerateAsync` reads page by page,
`Configuration.ExportDocumentAsync` and `ImportDocumentAsync` move a whole set of hosts as one document, `Redact` takes the
secrets out of a copy to share, `CreateBatch` sends several calls in one request, and `History.PushAsync` stores values with their
own clocks.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server you may change, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL` and `ZABBIX_API_TOKEN`
  set as [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows. The token's
  user must be allowed to import configuration: a super admin's token on the lab.
- The LabSetup sample's hosts: `dotnet run --project samples/LabSetup`.

## Run it

```bash
dotnet run --project samples/CopyHosts
```

Run it again at any time: it updates the copies, and never copies a copy.

## Expected output

```text
exported: 5 hosts, with 0 secrets
written:  /src/community-zabbix/samples/CopyHosts/bin/Debug/net10.0/hosts.redacted.json
copied:   sample-web-01 (4 items) to sample-web-01-copy (4 items)
copied:   sample-orders-01 (4 items) to sample-orders-01-copy (4 items)
copied:   sample-push-01 (6 items) to sample-push-01-copy (6 items)
copied:   sample-worker-01 (2 items) to sample-worker-01-copy (2 items)
copied:   sample-branch-01 (1 items) to sample-branch-01-copy (1 items)
storing:  values for the copy, once the server has loaded it
stored:   2 of 2 values of app.requests
```

The lab's hosts have no secrets. Give one an SNMP interface with a community or a pre-shared key, and the count rises and the file
has `***REDACTED***` in the secret's place. The values take up to ten seconds: the server refuses a value of an item it hasn't
loaded yet, and the program sends the refused ones again, for a minute at most.

## On the server

*Data collection > Hosts* lists the copies in the host group `SDK samples`, with the items, discovery rules and triggers of their
sources. *Monitoring > Latest data* shows `app.requests` of `sample-web-01-copy`, 7, and its graph a value of 12 five minutes
before.

## Clean up

```bash
dotnet run --project samples/CopyHosts -- --cleanup
```

This deletes every host of the group `SDK samples` whose name ends with `-copy`. Do it before LabSetup's own `--cleanup`, which
keeps the group while it holds hosts LabSetup didn't create. The redacted document is in the build's output folder.

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[4. The API at scale](../../docs/sdk/04-api-at-scale.md) explains what this sample uses. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
