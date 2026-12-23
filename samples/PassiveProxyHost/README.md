<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PassiveProxyHost

A passive proxy in a worker service, registered by one call on the host builder and set up from `appsettings.json`. The server
connects to it: it pushes the proxy's configuration and pulls the values the site's agents and senders gave the proxy's trapper.
A SQLite database keeps the values the server hasn't taken yet across a restart, and a service from the container answers the
tasks the server hands the proxy. It starts at `builder.AddZabbixPassiveProxy`, `UseEntityFrameworkStore` and `OnTask`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- The [lab server](../../docs/start/lab.md), or another Zabbix server that can connect to this machine.
- On the server, a passive proxy `sample_dmz` at this machine's address and port 10053, and a host `sample-dmz-01` the proxy
  monitors, with a trapper item `app.requests`. The [LabSetup](../LabSetup/README.md) sample creates them when it has the
  address the server reaches this machine at. For the lab, whose server runs in a container, that is the gateway of the Docker
  network, such as `172.18.0.1`
  ([Let the server reach your machine](../../docs/start/lab.md#let-the-server-reach-your-machine)). Then:
  `dotnet run --project samples/LabSetup -- --address 172.18.0.1`.

## Run it

```bash
dotnet run --project samples/PassiveProxyHost
```

`dotnet run` starts the program in the Development environment, which `Properties/launchSettings.json` sets, so
`appsettings.Development.json` is read over `appsettings.json`. The first file holds the lab's addresses and the second the
shape of a production file, whose names (`zbx-server-01`, `zabbix.example`) stand for yours. For a server of your own, change
the addresses in `appsettings.Development.json`, or set the same keys in the environment. The row is
`Zabbix:Proxies:sample_dmz`, and each key has a reason:

| Key | Production file | Development file | Set it to |
| --- | --- | --- | --- |
| `Version` | `7.4` | `7.0` | The server's major and minor version. A server never configures a proxy of another one. |
| `Server` | `zbx-server-01` | `172.16.0.0/12` | The address, network or name the server connects from. No one else may push configuration or pull values. |
| `Trapper:Port` | `10051` | `10053` | The port the server, the agents and the senders reach. |
| `Trapper:AllowedPeers` | `10.0.0.0/8` | `127.0.0.1` | The agents and senders of the site. |

Then send the proxy a value from another terminal, with the [SendValues](../SendValues/README.md) sample:

```bash
ZABBIX_SERVER=127.0.0.1:10053 dotnet run --project samples/SendValues -- sample-dmz-01 app.requests 5
```

Ctrl+C stops the worker.

## Expected output

```text
info: Community.Zabbix.ZabbixListener[6000]
      Listening on 0.0.0.0:10053, accepting Unencrypted, peers 127.0.0.1,172.16.0.0/12
info: Community.Zabbix.ZabbixPassiveProxy[7000]
      Proxy sample_dmz holds configuration revision 836 (full sync True): 1 host(s), 1 item(s)
```

The server connects within a few seconds and pushes the configuration: event 7000, repeated as the server's configuration
changes. Without that line the server can't reach this machine at the address the proxy has on the server, or connects from an
address outside `Server`. The SendValues command prints:

```text
Sent 5 to app.requests of sample-dmz-01 at 127.0.0.1:10053: processed 1, failed 0 of 1
```

## On the server

*Monitoring > Latest data* shows 5 for `app.requests` of `sample-dmz-01` once the server has pulled the proxy's values, within a
few seconds. *Administration > Proxies* shows `sample_dmz` with a *Last seen* of a few seconds.

## Clean up

The values the server hasn't taken yet are in the SQLite file `sample_dmz.db` beside the built program
(`samples/PassiveProxyHost/bin/Debug/net10.0/`), unless `ConnectionStrings:buffer` names another database: delete the file.
`dotnet run --project samples/LabSetup -- --cleanup` deletes the proxy and its host.

## Read next

[11. Proxies](../../docs/sdk/11-proxies.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
