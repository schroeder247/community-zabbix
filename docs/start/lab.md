<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Run a lab server

Both learning paths create and delete objects on a Zabbix server. Use a lab server of your own, never production: in a codespace in
your browser, with nothing to install, or in four containers on any machine with Docker.

> [!CAUTION]
> Provided "as is", without warranty of any kind: use at your own risk. The walk-throughs and exercises change the server they
> connect to.

## Use a codespace

[![Open in GitHub Codespaces](https://github.com/codespaces/badge.svg)](https://codespaces.new/schroeder247/community-zabbix)

A codespace is a development environment that GitHub runs for you, with Visual Studio Code in your browser. This repository's
serves both paths, and has everything ready when it opens:

- A Zabbix 7.0 LTS server and its frontend. The frontend is on port 8080, which the codespace forwards to your browser: sign in
  as `Admin`, with the password `zabbix`.
- A Zabbix agent 2, at `localhost:10060`, for the exercises that read an agent. Port 10050 stays free for the agents you run.
- An API token for Admin, in `~/.zabbix-lab/token`, and the settings the samples and scripts read, in every terminal:
  `ZABBIX_URL`, `ZABBIX_SERVER`, and `ZABBIX_API_TOKEN`.
- The .NET SDK, PowerShell 7.6, and the three PowerShell modules, built from this repository and installed by name.

Inside the codespace, the server is at the addresses the paths use: the frontend at `http://localhost:8080/` and the trapper at
`localhost:10051`. Run a [single-file sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/SingleFile) to
check it works:

```bash
dotnet run samples/SingleFile/ListHosts.cs
```

In PowerShell, connect with the token the codespace made:

```powershell
$token = ConvertTo-SecureString $env:ZABBIX_API_TOKEN -AsPlainText -Force
Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken $token -Trapper localhost:10051
```

The lab keeps its hosts when the codespace stops and starts again. To start from an empty server, delete the codespace and
create another. A codespace uses your GitHub account's Codespaces hours: stop it when you're done.

## Start the server

To run the lab on your own machine instead, start the four containers: a database, the server, the frontend, and an agent.

```bash
docker network create zabbix
docker run -d --name zabbix-db --network zabbix -p 127.0.0.1:5432:5432 -e POSTGRES_USER=zabbix -e POSTGRES_PASSWORD=zabbix postgres:16
docker run -d --name zabbix-server --network zabbix -p 10051:10051 -e ZBX_STATSALLOWEDIP=0.0.0.0/0 \
  -e ZBX_CACHEUPDATEFREQUENCY=1 -e ZBX_STARTCONNECTORS=1 \
  -e DB_SERVER_HOST=zabbix-db -e POSTGRES_USER=zabbix -e POSTGRES_PASSWORD=zabbix zabbix/zabbix-server-pgsql:alpine-7.0-latest
docker run -d --name zabbix-web --network zabbix -p 8080:8080 -e ZBX_SERVER_HOST=zabbix-server \
  -e DB_SERVER_HOST=zabbix-db -e POSTGRES_USER=zabbix -e POSTGRES_PASSWORD=zabbix zabbix/zabbix-web-nginx-pgsql:alpine-7.0-latest
docker run -d --name zabbix-agent --network zabbix -p 10060:10050 -e ZBX_HOSTNAME=lab-agent \
  -e ZBX_SERVER_HOST=zabbix-server -e ZBX_PASSIVESERVERS=0.0.0.0/0 -e ZBX_ACTIVE_ALLOW=false zabbix/zabbix-agent2:alpine-7.0-latest
```

- The frontend is `http://localhost:8080/`, with the user `Admin` and the password `zabbix`. The server takes a minute to create
  its database the first time.
- The trapper is `localhost:10051`.
- The agent answers your machine at `localhost:10060`, and the server at `zabbix-agent:10050`. Port 10050 on your machine stays
  free for the agents the paths run.
- The database is at `localhost:5432`, for this machine alone, with the user and the password `zabbix`. Only
  [Explore the Zabbix database](../guides/explore-the-database.md) needs it: leave out `-p 127.0.0.1:5432:5432` if the port is taken.
- `ZBX_STATSALLOWEDIP` lets any address read the server's statistics and queue (`zabbix.stats`), and `ZBX_PASSIVESERVERS` lets any
  address read the agent. Both are right only on a lab server.
- `ZBX_CACHEUPDATEFREQUENCY=1` makes the server reload its configuration every second. A server acts on a host, an item or a proxy
  you create only after its next configuration refresh, and by default that comes every 10 seconds (`CacheUpdateFrequency`). The
  chapters say where a step waits for the refresh, because on your own server it does. On the lab, the wait is a second.
- `ZBX_STARTCONNECTORS=1` starts a connector worker. Without one, the default, the server streams nothing to a connector
  ([Receive a connector's stream](../sdk/12-listeners.md#receive-a-connectors-stream)).
- The codespace's server has the same three settings.
- Over plain `http`, the SDK and the modules send a credential only to a loopback host, such as `localhost`. To reach a lab server on
  another machine, give it HTTPS.
- [Zabbix's container guide](https://www.zabbix.com/documentation/current/en/manual/installation/containers) has the images for 7.4
  and 8.0, and the other settings.

## Create an API token

The frontend shows a token's secret once, when you create it.

1. Sign in to the frontend as `Admin`.
2. Go to *Users > API tokens*, and select *Create API token*.
3. Name it, select *Add*, and copy the secret.

Keep the token out of your source and your scripts. The .NET samples read it from the `ZABBIX_API_TOKEN` environment variable, and
the PowerShell modules take it as a `SecureString`. The PowerShell walk-through also shows how to make a token from the shell.

## Point the samples and scripts at it

The [samples](../../samples/README.md) read their server from the environment:

```bash
export ZABBIX_URL=http://localhost:8080/
export ZABBIX_API_TOKEN=<the secret you copied>
export ZABBIX_SERVER=localhost
```

The samples that report to a host or a proxy use objects of their own, which the LabSetup sample creates. Run it once, from the
root of a clone of the repository. It creates only what is missing, and `--cleanup` deletes what it created:

```bash
dotnet run --project samples/LabSetup                  # hosts named sample-…, in the host group "SDK samples"
dotnet run --project samples/LabSetup -- --cleanup     # when you're done with the samples
```

In PowerShell, connect with the address and the trapper:

```powershell
Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken (Read-Host -AsSecureString 'API token') -Trapper localhost:10051
```

## Send values from your machine

The server runs in a container, so it sees your values arrive from Docker's network, not from `localhost`. A trapper item accepts
values only from its allowed hosts. Both walk-throughs set the items they create to accept every address, which is right only on a
lab server.

## Let the server reach your machine

A passive agent or a passive proxy that you run on your machine is polled by the server. So the server must reach your machine, and
the agent or the proxy must allow the address the server connects from. The server runs in a container, where `localhost` is the
container itself. It reaches your machine at the gateway address of the lab's Docker network, and connects from an address in that
network's subnet. Read both:

```bash
docker network inspect zabbix --format '{{(index .IPAM.Config 0).Gateway}} {{(index .IPAM.Config 0).Subnet}}'
```

```text
172.18.0.1 172.18.0.0/16
```

- The first value is the address to give the server: a host's agent interface, or a passive proxy's address. The second is the peer
  the agent or the proxy allows. Use your own two values wherever a chapter writes `172.18.0.1` and `172.18.0.0/16`.
- In a codespace, the containers share the workspace's network. The address is `127.0.0.1`, and so is the peer.
- With Docker Desktop, a container reaches your machine as `host.docker.internal` instead, and the address it connects from can
  differ. An agent or a proxy logs each peer it refuses, with its address: that address is the one to allow.
- An active agent or an active proxy connects to the server, at `localhost:10051`, and needs none of this.

## Start again, or remove the lab

Removing the containers deletes everything the server holds.

```bash
docker rm -f zabbix-agent zabbix-web zabbix-server zabbix-db
docker network rm zabbix
```

## Next steps

- [Zabbix concepts](zabbix-concepts.md), if Zabbix is new to you.
- Pick your path: [the .NET SDK](../sdk/README.md) or [the PowerShell modules](../powershell/README.md).
