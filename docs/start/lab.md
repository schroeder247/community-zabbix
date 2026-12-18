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
`localhost:10051`. Run a [single-file sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/SingleFile) to check it works:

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
docker run -d --name zabbix-db --network zabbix -e POSTGRES_USER=zabbix -e POSTGRES_PASSWORD=zabbix postgres:16
docker run -d --name zabbix-server --network zabbix -p 10051:10051 -e ZBX_STATSALLOWEDIP=0.0.0.0/0 \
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
- `ZBX_STATSALLOWEDIP` lets any address read the server's statistics and queue (`zabbix.stats`), and `ZBX_PASSIVESERVERS` lets any
  address read the agent. Both are right only on a lab server.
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

In PowerShell, connect with the address and the trapper:

```powershell
Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken (Read-Host -AsSecureString 'API token') -Trapper localhost:10051
```

## Send values from your machine

The server runs in a container, so it sees your values arrive from Docker's network, not from `localhost`. A trapper item accepts
values only from its allowed hosts. Both walk-throughs set the items they create to accept every address, which is right only on a
lab server.

## Start again, or remove the lab

Removing the containers deletes everything the server holds.

```bash
docker rm -f zabbix-agent zabbix-web zabbix-server zabbix-db
docker network rm zabbix
```

## Next steps

- [Zabbix concepts](zabbix-concepts.md), if Zabbix is new to you.
- Pick your path: [the .NET SDK](../sdk/README.md) or [the PowerShell modules](../powershell/README.md).
