<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
<p align="center">
  <img src="assets/logo.svg" alt="Community Zabbix logo" width="96">
</p>

# Community Zabbix

[![CI](https://github.com/schroeder247/community-zabbix/actions/workflows/ci.yml/badge.svg)](https://github.com/schroeder247/community-zabbix/actions/workflows/ci.yml)
[![Docs](https://github.com/schroeder247/community-zabbix/actions/workflows/docs.yml/badge.svg)](https://schroeder247.github.io/community-zabbix/)
[![License: MPL-2.0](https://img.shields.io/badge/license-MPL--2.0-blue.svg)](LICENSE)
[![Status: release candidate](https://img.shields.io/badge/status-release%20candidate-yellow.svg)](#status)

A .NET SDK and PowerShell modules for Zabbix 7.0, 7.4, and 8.0. Manage Zabbix through its API, send and read monitoring
data, and run agents and proxies inside your own applications and scripts.

**[Documentation](https://schroeder247.github.io/community-zabbix/)** ·
**[Wiki](https://github.com/schroeder247/community-zabbix/wiki)** ·
[PowerShell quickstart](docs/powershell/01-quickstart.md) ·
[.NET quickstart](docs/sdk/01-quickstart.md) ·
[Samples](samples/README.md) ·
[Changelog](CHANGELOG.md)

## What's in it

| Part | What it does | .NET package | PowerShell module |
| --- | --- | --- | --- |
| API client | Reads and changes hosts, items, problems, users, and every other API object | `Community.Zabbix.Sdk` | `Community.Zabbix` |
| Protocol client | Sends values and reads agents, as `zabbix_sender` and `zabbix_get` do | `Community.Zabbix.Wire` | `Community.Zabbix` |
| Agent | Reports your application's metrics, and answers item keys with your code | `Community.Zabbix.Agent` | `Community.Zabbix.Agent` |
| Proxy and listeners | Runs a proxy, a trapper, or a passive agent in your process | `Community.Zabbix.Proxy` | `Community.Zabbix.Proxy` |

There are also packages for durable stores, plugins, monitoring .NET applications, and testing.
[Choose a package](https://github.com/schroeder247/community-zabbix/wiki/Choose-a-package) helps you pick, and the
[overview](docs/start/overview.md) explains each one.

## Quickstart

You need a Zabbix server and an API token. To try it with nothing to install, open
[a codespace](docs/start/lab.md#use-a-codespace): it has a lab server and the modules ready.

Nothing is published yet, so build the module from source. You need PowerShell 7.6 or later and
[.NET SDK 11.0.101](https://dotnet.microsoft.com/download/dotnet/11.0), exactly that version. The first build takes a few minutes.

```powershell
git clone https://github.com/schroeder247/community-zabbix
cd community-zabbix
dotnet build src/Zabbix.PowerShell -c Release
Import-Module ./src/Zabbix.PowerShell/bin/Release/net10.0/Community.Zabbix.psd1

Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken (Read-Host -AsSecureString 'API token')
Get-ZbxHost -Name 'web-*' | Format-Table HostName, VisibleName, Status
```

The same in C#, with [your own build of the packages](docs/start/install.md#use-your-own-build):

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

var hosts = await zabbix.Hosts
    .Where(h => h.HostName.Like("web-*"))
    .ToListAsync();
foreach (ZabbixHost host in hosts)
    Console.WriteLine($"{host.HostName}: {host.Status}");
```

Both list the hosts whose name starts with `web-`. A new server has none yet, so try `Zabbix*` there: it finds the server's own host.

## Where to go next

| You want to | Go to |
| --- | --- |
| Learn step by step | [The PowerShell path](docs/powershell/README.md) or [the .NET path](docs/sdk/README.md) |
| Copy a recipe, or get a quick answer | [The wiki](https://github.com/schroeder247/community-zabbix/wiki) |
| Replace a Python script, or `zabbix_sender` and `curl` | [Python, C# and PowerShell side by side](docs/guides/from-python-to-csharp-and-powershell.md), and [Move from Zabbix's tools](docs/guides/move-from-zabbix-tools.md) |
| Look up a command or a type | [Commands](docs/reference/Community.Zabbix/README.md) and [the .NET API](https://schroeder247.github.io/community-zabbix/api/) |
| Learn how Zabbix works | [Zabbix concepts](docs/start/zabbix-concepts.md) |
| Report a bug or contribute | [Issues](https://github.com/schroeder247/community-zabbix/issues) and [CONTRIBUTING.md](CONTRIBUTING.md) |
| Report a vulnerability | [SECURITY.md](SECURITY.md), not a public issue |

## Status

1.0.0-rc.1 will be the first release, the release candidate for 1.0.0. The public API is complete, and changes before 1.0.0
only to fix what the candidate shows. One maintainer answers issues, on a best-effort basis.

## License

[Mozilla Public License 2.0](LICENSE); every file states it, and `reuse lint` checks that. The modules' third-party
notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). [License, trademark, and warranty](docs/LEGAL.md)
explains it.

> [!WARNING]
> Provided "as is", without warranty of any kind: use at your own risk. Test in a non-production environment first.

<p><img src="assets/third-party/zabbix-logo-2025.png" alt="Zabbix logo" width="200"> &nbsp; works with Zabbix 7.0, 7.4 and 8.0</p>

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
