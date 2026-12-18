<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# AskServer

Asks a server for its status and queue on its trapper port, as the web frontend does. The token goes over TLS, or unencrypted only to a server on this machine: for any other server, give the files of a certificate the trapper accepts, as an agent's TLSCertFile, TLSKeyFile and TLSCAFile name them.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Ask a server for its status and queue | `ZabbixWireClient.CreateBuilder` | `ZABBIX_SERVER`, `ZABBIX_API_TOKEN`; for a server not on this machine, its trapper's certificate in `ZABBIX_TLS_CERT_FILE`, `ZABBIX_TLS_KEY_FILE` and `ZABBIX_TLS_CA_FILE`, since the token never goes in clear |

## Run it

From the repository root:

```bash
export ZABBIX_SERVER=zabbix.example
export ZABBIX_API_TOKEN=<your API token>
export ZABBIX_TLS_CERT_FILE=…
export ZABBIX_TLS_KEY_FILE=…
export ZABBIX_TLS_CA_FILE=…
dotnet run --project samples/AskServer
```

## Read next

[The wire client](../../docs/sdk/05-wire-client.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
