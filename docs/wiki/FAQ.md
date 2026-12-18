<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# FAQ

## About the project

**Is this an official Zabbix product?**
No. It's an independent community project, free and open source.

**Is it ready for production?**
It's a release candidate for 1.0.0, and no release has been published yet. Test it against a lab server before you rely on it.

**Can I install it from nuget.org or the PowerShell Gallery?**
Not yet. Until the first release, [build it from source](../start/install.md#from-source).

**Can I use it in a commercial product?**
Yes, under the MPL-2.0. If you change its source files and distribute them, share those files. [The license page](../LEGAL.md)
explains it in plain English.

## Choosing

**PowerShell or .NET?**
PowerShell for administration and scripts, .NET for applications. The modules are built on the SDK, so both behave the same way.

**Do I need an API token to send values?**
No. The sender protocol has no login. The item's allowed hosts decide who may send, and TLS can protect the connection.

**Does an SDK agent replace Zabbix's own agent?**
It can answer many of Zabbix's keys, but it's made to report on your application from inside it. See
[Bundled items](../reference/bundled-items.md) for the keys it answers, and the ones it doesn't.

**Does it work with Zabbix 6.0?**
No. It supports [7.0, 7.4 and 8.0](Zabbix-versions.md).

## Using it

**How do I try it without touching production?**
Open [a codespace](../start/lab.md#use-a-codespace), or start [four containers](../start/lab.md#start-the-server).

**Where should I keep the API token?**
Outside your source: in a secret store, user secrets or an environment variable. The PowerShell commands take it only as a
`SecureString`.

**Why does the first value I send to a new item fail?**
The server hasn't loaded the item yet. It does so at its next configuration refresh. Send again after it.

**Does it retry?**
The SDK retries reads, and a write only when it never reached the server. The PowerShell commands try once, unless you pass
`-MaximumRetryCount`.

**Can I use native AOT?**
Yes, with the API client, the wire client, the agents and the proxies.
[Trimming and native AOT](../reference/features.md#trimming-and-native-aot) lists the exceptions.

**Can I call an API method that has no command?**
Yes: `Invoke-ZbxApi -Method <object.method> -Body @{ … }`.
