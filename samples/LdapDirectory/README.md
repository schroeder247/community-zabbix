<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# LdapDirectory

A passive agent that answers a directory's named searches, from `searches.json`: `ldap.count[<search>]` and
`ldap.discovery[<search>]` on Windows, Linux (with OpenLDAP's libldap) and macOS, and `ad.replication.failures[<dc>]` on a
Windows member of the domain. It starts at `ZabbixPassiveAgent.CreateBuilder`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A directory the machine reaches over LDAP, and on Linux OpenLDAP's libldap.
- `samples/LdapDirectory/searches.json` with `server`, `port` and each search's `base` set to your directory's. A simple bind,
  with `userName` in the file and the password in `ZABBIX_LDAP_PASSWORD`, needs LDAPS, or StartTLS on Windows; with no `userName`
  the agent binds as its own account. On Linux and macOS, `trustedCertificatesDirectory` names the folder of the authority's
  certificate, in the layout `openssl rehash` makes.
- For the server to poll it: a Zabbix server or proxy that reaches this machine on port 10050. The lab has no directory, and the
  sample needs none of the lab's objects.

## Run it

```bash
export ZABBIX_SERVER=zabbix.example        # the server or proxy: the one peer the agent answers
dotnet run --project samples/LdapDirectory
```

In PowerShell the first line is `$env:ZABBIX_SERVER = 'zabbix.example'`. Here `ZABBIX_SERVER` isn't a destination: a passive
agent sends nothing, and the variable names the one address or DNS name that may poll it. Without it, only this machine may. The
agent answers on port 10050 until Ctrl+C.

To see an answer without a Zabbix server, leave `ZABBIX_SERVER` unset and read a key from a second terminal with the
[ReadAgentItem](../ReadAgentItem/README.md) sample:

```bash
dotnet run --project samples/ReadAgentItem -- 127.0.0.1 'ldap.count[lockedAccounts]'
```

## Expected output

With `ZABBIX_SERVER` unset, the agent prints what it answers and to whom:

```text
Answering ldap.count[<search>], ldap.discovery[<search>] and ad.replication.failures[<dc>] on port 10050 to this machine only: set ZABBIX_SERVER to the address of the server or proxy that polls. Press Ctrl+C to stop.
Stopped.
```

ReadAgentItem prints the count. When the directory can't be reached, as with the file's `dc01.example.com`, and for a search the
file doesn't name, it prints the agent's reason:

```text
ldap.count[lockedAccounts] at 127.0.0.1 is not supported: The LDAP server is unavailable.
ldap.count[nosuch] at 127.0.0.1 is not supported: No search is named nosuch. searches.json names disabledAccounts, domainControllers, lockedAccounts.
```

## On the server

Give a host a Zabbix agent interface at this machine's address, port 10050, and an item of type *Zabbix agent* for each key,
such as `ldap.count[lockedAccounts]`. For `ldap.discovery[<search>]`, create a discovery rule of type *Zabbix agent*: each row
has `{#DN}` and a macro per attribute of the search, such as `{#SAMACCOUNTNAME}`. `lockoutTime` stays set until an account next
signs in, so `lockedAccounts` also counts accounts whose lockout has run out.

## Clean up

The sample creates nothing on the server. Delete the items and the rule you created for it.

## Read next

[8. Custom items](../../docs/sdk/08-custom-items.md) explains what this sample uses. The [samples](../README.md) list the
others.

Provided "as is", without warranty of any kind: use at your own risk.
