<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# WatchValues

Reads a host group's items every 30 seconds and prints each value that is new since the last read, until you press Ctrl+C. It
starts at `HostGroups.ByName(name).Watch` and reads the `ZabbixWatcher` it returns as a stream.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL` and `ZABBIX_API_TOKEN` set as
  [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows.

## Run it

```bash
dotnet run --project samples/WatchValues                     # the group "Zabbix servers", which every new server has
dotnet run --project samples/WatchValues -- "SDK samples"    # another group
```

## Expected output

```text
Watching the host group 'Zabbix servers' at http://localhost:8080/, a read every 30 seconds. Press Ctrl+C to stop.
21:06:09  Zabbix server  zabbix[triggers] = 1
21:06:56  Zabbix server  zabbix[version] = 7.0.32
…
23:23:44  Zabbix server  zabbix[process,poller,avg,busy] = 0
23:23:49  Zabbix server  zabbix[process,trapper,avg,busy] = 0.033804340477317285
…
23:24:47  Zabbix server  zabbix[preprocessing_queue] = 0
Stopped after 2 reads, 0 failed.
```

Each line is a value's time, host, key and value. The first read prints the latest value of every item, whatever its age, and
each later read only what changed. Ctrl+C prints the last line. A group the server doesn't have is one line,
`The server at http://localhost:8080/ has no host group 'nogroup'.`, and the exit code 1.

## On the server

Nothing changes. The same values are under *Monitoring > Latest data*, filtered by the host group.

## Clean up

Nothing to clean up: the sample only reads.

## Read next

[6. Read and watch values](../../docs/sdk/06-read-and-watch-values.md) explains what this sample uses. The
[samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
