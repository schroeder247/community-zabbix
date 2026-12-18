<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# LdapDirectory

A passive agent that answers a directory's named searches, from searches.json: ldap.count[<search>] and ldap.discovery[<search>] on Windows, Linux (with OpenLDAP's libldap) and macOS, and ad.replication.failures[<dc>] on a Windows member of the domain. A simple bind (userName, and ZABBIX_LDAP_PASSWORD) needs LDAPS or StartTLS; with no userName the agent binds as its own account. lockoutTime stays set until an account next signs in, so lockedAccounts also counts accounts whose lockout has run out.

| Shows | Starts at | Needs |
| --- | --- | --- |
| Answer a directory's named searches as counts and discovery rows on every system, and Active Directory's replication failures on Windows | `ZabbixPassiveAgent.CreateBuilder` | `ZABBIX_SERVER`; a directory and `searches.json`; OpenLDAP's libldap on Linux |

## Run it

From the repository root:

```bash
export ZABBIX_SERVER=zabbix.example
dotnet run --project samples/LdapDirectory
```

## Read next

[Items](../../docs/sdk/08-custom-items.md) explains what this sample uses. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
