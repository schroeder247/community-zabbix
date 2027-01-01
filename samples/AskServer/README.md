<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# AskServer

Asks a server for its status and its queue on the trapper port, as the web frontend does. The token goes over TLS, or
unencrypted only to a server on this machine. It starts at `ZabbixWireClient.CreateBuilder` with `WithToken`, then `PingAsync`,
`GetStatusAsync` and `GetQueueAsync`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_SERVER` and `ZABBIX_API_TOKEN` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows. The token must be a
  super admin's.
- For a server on another machine, the files of a certificate its trapper accepts, as an agent's `TLSCertFile`, `TLSKeyFile` and
  `TLSCAFile` name them, in `ZABBIX_TLS_CERT_FILE`, `ZABBIX_TLS_KEY_FILE` and `ZABBIX_TLS_CA_FILE`: the token never goes in
  clear. The lab's server runs on this machine and needs none.

## Run it

```bash
dotnet run --project samples/AskServer
```

Without `ZABBIX_SERVER` or `ZABBIX_API_TOKEN`, or with a certificate file and not its key and authority files, the program
prints how to use it.

## Expected output

```text
Connected to localhost: the trapper answers
Zabbix 7.0.32: 12 hosts and 292 items enabled, 4.5 new values per second
proxy 61: 1 hosts, 0.0 new values per second
proxy 62: 1 hosts, 0.0 new values per second
proxy 63: 1 hosts, 0.0 new values per second
item type 7: 0 overdue 5-10 s, 0 over 10 min
```

The counts are your server's. There is a line for each proxy, and one for each item type that has items in the queue. An item
type is the API's number for it, as the server sends it: 7 is *Zabbix agent (active)*.

## On the server

Nothing changes. The same figures are under *Reports > System information* and *Administration > Queue*.

## Clean up

Nothing to clean up: the sample only reads.

## Read next

[5. The wire client](../../docs/sdk/05-wire-client.md) explains what this sample uses. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
