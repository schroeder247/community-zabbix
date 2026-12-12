<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Run a lab server

Both learning paths create and delete objects on a Zabbix server. Use a lab server of your own, never production. Zabbix's container
images run one in three containers on any machine with Docker.

> [!CAUTION]
> Provided "as is", without warranty of any kind: use at your own risk. The walk-throughs and exercises change the server they
> connect to.

## Start the server

```bash
docker network create zabbix
docker run -d --name zabbix-db --network zabbix -e POSTGRES_USER=zabbix -e POSTGRES_PASSWORD=zabbix postgres:16
docker run -d --name zabbix-server --network zabbix -p 10051:10051 \
  -e DB_SERVER_HOST=zabbix-db -e POSTGRES_USER=zabbix -e POSTGRES_PASSWORD=zabbix zabbix/zabbix-server-pgsql:alpine-7.0-latest
docker run -d --name zabbix-web --network zabbix -p 8080:8080 -e ZBX_SERVER_HOST=zabbix-server \
  -e DB_SERVER_HOST=zabbix-db -e POSTGRES_USER=zabbix -e POSTGRES_PASSWORD=zabbix zabbix/zabbix-web-nginx-pgsql:alpine-7.0-latest
```

- The frontend is `http://localhost:8080/`, with the user `Admin` and the password `zabbix`.
- The trapper is `localhost:10051`.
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
docker rm -f zabbix-web zabbix-server zabbix-db
docker network rm zabbix
```

## Next steps

- [Zabbix concepts](concepts.md), if Zabbix is new to you.
- Pick your path: [the .NET SDK](dotnet.md) or [the PowerShell modules](powershell.md).
