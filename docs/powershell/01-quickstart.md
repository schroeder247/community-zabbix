<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 1. Your first commands

**The PowerShell path** · Chapter 1 of 8 · Before this: [Run a lab server](../start/lab.md)

## Why it's included

This chapter shows the module's main ideas in about fifteen minutes: a connection, typed objects, the pipeline, and
values sent and read back. Later chapters cover each in depth.

## What you'll do

In this walk-through, you use the `Community.Zabbix` module to connect to a Zabbix server, create a host with a trapper item, change it,
send it a value, read the value back, handle an error, and clean up.

Every command runs against Zabbix 7.0, 7.4, and 8.0. The output is from a 7.0.32 server. 7.4 and 8.0 print the same, apart from
the version, the ids, and the clock.

> [!CAUTION]
> Provided "as is", without warranty of any kind: use at your own risk. The walk-through creates and deletes objects on the server it
> connects to. Run it against a lab server, not production.

## Prerequisites

- PowerShell 7.6 or later, the first PowerShell on .NET 10.
- A Zabbix 7.0, 7.4, or 8.0 server you may create objects on, its frontend URL, and its trapper (`zabbix.example:10051`). To run one,
  see [Run a lab server](../start/lab.md).
- A user that may create hosts. Its user name and password are enough to start. An API token works too: in the frontend, go to
  *Users > API tokens > Create API token*, and copy the secret, which it shows once.

> [!IMPORTANT]
> No release has been published yet, so the PowerShell Gallery doesn't have the module. Until 1.0.0-rc.1 is published, build it from the
> repository as shown below. In a [codespace](../start/lab.md#use-a-codespace) the modules are built and installed already, so
> `Import-Module Community.Zabbix` is enough.

Build the module from the repository with .NET SDK 11.0.101, and import the built manifest. [Install](../start/install.md) has the
other ways, including how to import the modules by name.

```powershell
git clone https://github.com/schroeder247/community-zabbix
cd community-zabbix
dotnet build src/Zabbix.PowerShell -c Release
Import-Module ./src/Zabbix.PowerShell/bin/Release/net10.0/Community.Zabbix.psd1
```

From the first release on, install the module from the PowerShell Gallery instead:

```powershell
Install-PSResource Community.Zabbix -Prerelease
```

The commands below name the server `https://zabbix.example/` and its trapper `zabbix.example:10051`. Replace them with your server's
addresses. On the [lab server](../start/lab.md) they are `http://localhost:8080/` and `localhost:10051`.

## 1. Connect

```powershell
$token = Read-Host -AsSecureString 'API token'
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -Trapper zabbix.example:10051 -PassThru
(Get-ZbxApiInfo).Version
```

```text
Name           ApiVersion Endpoint                                Trapper              IsClosed
----           ---------- --------                                -------              --------
zabbix.example 7.0.32     https://zabbix.example/api_jsonrpc.php zabbix.example:10051 False

Major  Minor  Build  Revision
-----  -----  -----  --------
7      0      32     -1
```

- `-Uri` takes the frontend URL or the API endpoint.
- `-ApiToken` takes a `SecureString`, never a plain or positional string.
- `-Trapper` is `host` or `host:port`, with port 10051 if you name none. Several are the nodes of an HA pair, tried in order.
  Without it, the commands that use it ask the API for the active HA node.
- A credential the server refuses ends the command with an error and adds no connection: `ZabbixApi.SessionTerminated` for an
  unknown token, and `ZabbixApi.LoginFailed` for a wrong password.
- The connection belongs to this runspace. A job or a `ForEach-Object -Parallel` branch starts unconnected: pass the connection
  in (`-Connection $using:zbx`, with `$zbx` from `Connect-ZbxServer -PassThru`) instead of connecting again
  (`Get-Help about_Community.Zabbix_Sessions`).

No token yet? Log in with `-Credential`, which works for the whole walk-through. `New-ZbxToken -Generate` then makes a token.
Its `Secret` property holds the secret as a `SecureString`, and the server shows it only this once.

```powershell
Connect-ZbxServer -Uri https://zabbix.example/ -Credential (Get-Credential) -Trapper zabbix.example:10051
$lessonToken = New-ZbxToken -Name 'Getting started' -Generate -ErrorAction Stop
$token = $lessonToken.Secret
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -Trapper zabbix.example:10051
```

## 2. Look around

```powershell
Get-ZbxHostGroup -Name 'Linux servers' | Select-Object GroupId, Name
Get-ZbxHost -Name 'Zabbix server' | Select-Object HostId, HostName, VisibleName, Status
Get-ZbxHost -Name 'Zabbix server' | Get-Member -MemberType Property
```

```text
GroupId Name
------- ----
2       Linux servers

HostId HostName      VisibleName   Status
------ --------      -----------   ------
10084  Zabbix server Zabbix server Enabled
```

- Results are typed records with the SDK's property names. A host's technical name (the API's `host`) is `HostName`, and its
  visible name (`name`) is `VisibleName`. `Get-Member` lists them: 48 on a 7.0 host.
- `-Name` matches the whole name exactly, as Zabbix stores it. `*` and `?` are wildcards (`Get-ZbxHost -Name 'web-*'`), and a
  pattern ignores case, as Zabbix's search does.

## 3. Create a host group, a host, and a trapper item

```powershell
$group = New-ZbxHostGroup -Name 'Web servers' -ErrorAction Stop
$web = New-ZbxHost -Name 'web-01' -Group $group -ErrorAction Stop -InterfaceType Agent -InterfaceIP '10.0.0.11' `
    -Tag @{ env = 'prod'; role = 'web' }
$item = New-ZbxItem -HostId $web.HostId -Name 'Requests' -Key 'app.requests' -Type Trapper -ValueType Unsigned `
    -TrapperHosts '0.0.0.0/0,::/0'
$item | Select-Object ItemId, Name, Key, Type, ValueType
```

```text
ItemId    : 54301
Name      : Requests
Key       : app.requests
Type      : Trapper
ValueType : Unsigned
```

A `New-` command creates the object and writes it back as the server stored it.

| Parameter | What it takes |
| --- | --- |
| `-Name` | The API's `host` field. `-Host` is its alias, and the visible name is `-DisplayName`. |
| `-Group` | Names, ids, or objects. |
| `-InterfaceType`, `-InterfaceIP` | One agent interface, on port 10050 by default. `-Interface` takes any number, each built with `New-ZbxInterface` or written as a hashtable. |
| `-Tag` | One hashtable per tag, or one hashtable of `name = value` pairs, as here. |
| `-TrapperHosts` | The item's allow-list of senders. 8.0 defaults it to `{$TRAPPER.ALLOWED_HOSTS}` (localhost). `0.0.0.0/0,::/0` accepts everyone, which is right only on a lab server. |
| `-AdditionalProperty` | Any field without a parameter (`Get-Help about_Community.Zabbix_Properties`). |

## 4. Change the host through the pipeline

```powershell
$web | Set-ZbxHost -Description 'Front-end web server' -WhatIf
$web | Set-ZbxHost -Description 'Front-end web server' -PassThru | Select-Object HostName, Description
Add-ZbxTag -Host 'web-01' -Name 'team' -Value 'platform'
(Get-ZbxHost -Name 'web-01' -Include Tags).Tags | Select-Object Tag, Value
```

```text
What if: Performing the operation "Set host" on target "host 'web-01' (14524)".

HostName Description
-------- -----------
web-01   Front-end web server

Tag  Value
---  -----
role web
env  prod
team platform
```

- `-WhatIf` shows what would change and changes nothing.
- `Set-` and `Remove-` take their objects by `-Name`, by `-Id`, or from the pipeline (objects, ids, or names), and change them
  in one API call when the pipeline ends. `Set-` renames with `-NewName`.
- `Set-` writes nothing by itself. `-PassThru` reads the changed objects back and writes them.

`Get-Help about_Community.Zabbix_Pipeline` has the details.

## 5. Send a value and read it back

```powershell
do {
    $sent = Send-ZbxData -HostName 'web-01' -Key 'app.requests' -Value 42
    if ($sent.Processed -eq 0) { Start-Sleep -Seconds 5 }
} while ($sent.Processed -eq 0)
$sent

do { $last = $item | Get-ZbxHistory -First 1 -SortField Clock -SortOrder Descending } until ($last)
$last
```

```text
WARNING: Zabbix reported 1 of 1 value(s) failed at zabbix.example:10051

Processed Failed Total TimeSpent        HasFailures
--------- ------ ----- ---------        -----------
1         0      1     00:00:00.0000470 False

Clock                Hosts  ItemName Value
-----                -----  -------- -----
9/28/2026 2:33:57 PM web-01 Requests 42
```

- The first loop sends until the value is processed. The server learns about a new item at its next configuration-cache refresh,
  so the first send can come back `failed`, as in the warning above.
- The second loop reads until the value is there, because the server writes it to history a moment after it answers.
- With `-Server`, `Send-ZbxData` needs no connection, as `zabbix_sender` needs no API token.
- A piped item gives `Get-ZbxHistory` its id and its value type, which names the history table to read. `-From` and `-Till`
  bound the window.
- `-Filter` takes `history.get`'s own parameters instead: `@{ itemids = @($item.ItemId); history = 3 }`. `history` is the value
  type, and 3 is unsigned.

### Send over TLS

A host that accepts only encrypted connections (its `tls_accept`) takes values over TLS. Give the trapper's TLS once, at the
connection, or give a command TLS parameters of its own, which it uses instead:

```powershell
$key = Read-Host -AsSecureString -Prompt 'PSK'               # or -Psk ./web-01.psk, the path of a key file
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -Trapper zabbix.example:10051 -TrapperPskIdentity 'web-01' -TrapperPsk $key
Send-ZbxData -HostName 'web-01' -Key 'app.requests' -Value 42

# Certificates, as zabbix_sender's --tls-cert-file, --tls-key-file and --tls-ca-file:
Send-ZbxData -Server zabbix.example -HostName 'web-01' -Key 'app.requests' -Value 43 `
    -Certificate ./client.crt -CertificateKey ./client.key -CertificateAuthority ./ca.crt -ServerSubject 'CN=zabbix-server'
```

Every command that speaks the server's own protocol uses the connection's TLS: `Send-ZbxData`, `Get-ZbxQueue`,
`Get-ZbxServerStatus`, `Test-ZbxItem`, and others. [TLS and PSK](08-automation.md#encrypt-the-zabbix-protocol) has every
parameter.

## 6. Handle an error

```powershell
try {
    New-ZbxHostGroup -Name 'Web servers' -ErrorAction Stop
}
catch {
    $_.FullyQualifiedErrorId
    $_.Exception.Message
}
```

```text
ZabbixApi.Validation,Community.Zabbix.PowerShell.Commands.NewZbxHostGroupCommand
hostgroup.create: Invalid params. Host group "Web servers" already exists.
```

- A failed API call is a non-terminating error, or an exception with `-ErrorAction Stop`. Branch on the id's kind, not the message.
- Every id is `Zabbix<Layer>.<Kind>` (`ZabbixApi.Validation`, `ZabbixWire.ConnectionRefused`, `ZabbixHttp.ConnectionError`), or
  one word for the module's own rules (`ZabbixReferenceNotFound`).
- One failure is one error record. `Get-ZbxError` lists the recent ones.

## 7. Clean up

Use the ids returned in step 3. A wildcard can match a host somebody else created. If you created a token
in step 1, remove it before disconnecting as shown below.

```powershell
Remove-ZbxHost -Id $web.HostId -Confirm:$false -PassThru
Remove-ZbxHostGroup -Id $group.GroupId -Confirm:$false
Disconnect-ZbxServer
```

```text
Value
-----
14524
```

- `Remove-` commands that delete objects have ConfirmImpact High. PowerShell asks before deleting unless you pass
  `-Confirm:$false` or `-Force`. `-Force` never overrides `-WhatIf`.
- A `Remove-` writes nothing by itself. `-PassThru` writes the id of each object it deleted, here the host's.
- If you generated the *Getting started* token in step 1, run
  `Remove-ZbxToken -Id $lessonToken.TokenId -Confirm:$false` before `Disconnect-ZbxServer`.

## Check yourself

- Your token is never a plain string in a script or your history.
- You can create an object, change it through the pipeline, and remove it.
- You know why the first value sent to a new item can fail, and what to do about it.

## Next

[2. Connect and read](02-connect-and-read.md): connections to several servers, and every way to read objects.
