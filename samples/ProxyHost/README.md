<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ProxyHost

A site's worker service with two parts, each registered by one call on the host builder and set up from `appsettings.json`. An
active proxy, `sample_site`, takes the values of the site's senders and agents at its trapper and reports them to the server as
a Zabbix proxy does. An intake listener takes values too, and a wire client sends those on to the server. It starts at
`builder.AddZabbixActiveProxy`, `builder.AddZabbixListener`, `builder.AddZabbixWireClient` and `DrainAsync`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- The [lab server](../../docs/start/lab.md), or another Zabbix server whose trapper port 10051 this machine reaches.
- On the server, an active proxy `sample_site`, a host `sample-branch-01` the proxy monitors, and a host `sample-web-01`, each
  with a trapper item `app.requests`. The [LabSetup](../LabSetup/README.md) sample creates them:
  `dotnet run --project samples/LabSetup`.

## Run it

```bash
dotnet run --project samples/ProxyHost
```

`dotnet run` starts the program in the Development environment, which `Properties/launchSettings.json` sets, so
`appsettings.Development.json` is read over `appsettings.json`. The first file holds the lab's addresses and the second the
shape of a production file, whose names (`zbx-server-01`, `zabbix.example`) stand for yours. For a server of your own, change
the addresses in `appsettings.Development.json`, or set the same keys in the environment. In Development the proxy's trapper
listens on port 10052, since the lab's server holds 10051 on the same machine, and the intake on 10061; both admit this machine
alone.

Then send a value to each door from another terminal, with the [SendValues](../SendValues/README.md) sample:

```bash
ZABBIX_SERVER=127.0.0.1:10052 dotnet run --project samples/SendValues -- sample-branch-01 app.requests 9     # the proxy's trapper
ZABBIX_SERVER=127.0.0.1:10061 dotnet run --project samples/SendValues -- sample-web-01 app.requests 7        # the intake
```

Ctrl+C stops the worker.

## Expected output

```text
info: Community.Zabbix.ZabbixListener[6000]
      Listening on 0.0.0.0:10052, accepting Unencrypted, peers 127.0.0.1
info: Community.Zabbix.ZabbixListener[6000]
      Listening on 0.0.0.0:10061, accepting Unencrypted, peers 127.0.0.1
warn: Community.Zabbix.Proxy.ZabbixProxyUplink[7002]
      Proxy sample_site: the server (version 7.0.32) refused configuration to proxy version 7.4.0: (null)
info: Community.Zabbix.Proxy.ZabbixProxyUplink[7003]
      Proxy sample_site now announces protocol version 7.0.32 (was 7.4.0): the server runs 7.0.32
info: Community.Zabbix.Proxy.ZabbixProxyUplink[7000]
      Proxy sample_site holds configuration revision 836 (full sync True): 1 host(s), 1 item(s)
```

A server of another version than 7.4 refuses the first request once (event 7002), and the proxy adopts the server's version
(event 7003). Event 7002 again and again means the server has no active proxy named `sample_site`. Event 7000, repeated as the
server's configuration changes, shows the proxy's one host and one item.

The two SendValues commands print:

```text
Sent 9 to app.requests of sample-branch-01 at 127.0.0.1:10052: processed 1, failed 0 of 1
Sent 7 to app.requests of sample-web-01 at 127.0.0.1:10061: processed 1, failed 0 of 1
```

The proxy's value goes to the server with the proxy's next report. The intake's value goes at once, and the worker logs it:

```text
dbug: Community.Zabbix.ZabbixWireClient[1000]
      Sending 1 value(s) to localhost:10051
dbug: Community.Zabbix.ZabbixWireClient[1001]
      Sent 1 value(s) to localhost:10051: processed 1, failed 0
```

The lines that start with `dbug:` are the wire client's, which `appsettings.Development.json` turns on so that each delivery
shows; a production file leaves them off. The intake answers `processed 1` for any value, since it only passes values on: one
the server then refuses is event 1002 in the worker's log.

## On the server

*Monitoring > Latest data* shows 9 for `app.requests` of `sample-branch-01` and 7 for `app.requests` of `sample-web-01`.
*Administration > Proxies* shows `sample_site` with a *Last seen* of a few seconds.

## Clean up

The values stay in the items' history. `dotnet run --project samples/LabSetup -- --cleanup` deletes the proxy and the hosts.

## The proxy's name

A hosted proxy registers with the server under the name of its row, `Zabbix:Proxies:sample_site`, which is also the name of its
connection string. The sample's name has an underscore and no hyphen so that the row's keys can be environment variables
(`ConnectionStrings__sample_site`): bash and zsh can't `export` a name that holds a hyphen. A proxy the server already knows by
a name with a hyphen keeps such a row and says the server's name in its `HostName` key
(`Zabbix__Proxies__sample_site__HostName=dmz-proxy`), as an agent's row does.

## Read next

[11. Proxies](../../docs/sdk/11-proxies.md) and [12. Listeners](../../docs/sdk/12-listeners.md) explain what this sample uses.
The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
