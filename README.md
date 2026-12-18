<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Community Zabbix

[![CI](https://github.com/schroeder247/community-zabbix/actions/workflows/ci.yml/badge.svg)](https://github.com/schroeder247/community-zabbix/actions/workflows/ci.yml)
[![Docs](https://github.com/schroeder247/community-zabbix/actions/workflows/docs.yml/badge.svg)](https://github.com/schroeder247/community-zabbix/actions/workflows/docs.yml)
[![License: MPL-2.0](https://img.shields.io/badge/license-MPL--2.0-blue.svg)](LICENSE)
[![Status: release candidate](https://img.shields.io/badge/status-release%20candidate-yellow.svg)](#status)

A .NET SDK and PowerShell modules for Zabbix 7.0, 7.4, and 8.0.

Use Community Zabbix to:

- Manage Zabbix through its API: hosts, templates, items, triggers, users, and every other API object.
- Send values to Zabbix and read values from agents, as `zabbix_sender` and `zabbix_get` do.
- Report your application's metrics as a Zabbix agent, and answer item keys with your own code.
- Run a trapper, a passive agent, or a proxy inside your application, and an agent or a proxy from a script.

[Documentation](docs/README.md) | [.NET path](docs/sdk/README.md) | [PowerShell path](docs/powershell/README.md) | [API reference](https://schroeder247.github.io/community-zabbix/api/) | [Command reference](docs/reference/Community.Zabbix/README.md) | [Samples](samples/README.md) | [Changelog](CHANGELOG.md)

<p><img src="assets/third-party/zabbix-logo-2025.png" alt="Zabbix logo" width="200"> &nbsp; works with Zabbix 7.0, 7.4 and 8.0</p>

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.

> [!WARNING]
> Provided "as is", without warranty of any kind: use at your own risk. The author **cannot be held liable** for any operational impact, data loss, or system damage that may result from its use — including corrupted configuration, lost monitoring data, locked-out accounts, or leaked credentials. **Test in a non-production environment first.** See the [disclaimer of warranty](docs/LEGAL.md#disclaimer-of-warranty) and the full [LICENSE](LICENSE) for legal terms.

## Status

1.0.0-rc.1 is the release candidate for 1.0.0. Its public API is complete, and until 1.0.0 it changes only to fix what
the candidate shows; from 1.0.0 on it follows [Semantic Versioning](https://semver.org). It's a prerelease, so name it
when you install it, as below.

## Quickstart

### Prerequisites

- **.NET:** .NET 10 or .NET 11. Each package carries a build for both, the newest LTS and the newest STS release, and an
  application gets the one for its runtime. Building this repository takes the .NET 11 SDK.
- **PowerShell:** PowerShell 7.6 or 7.7, on Windows, macOS, or Linux.

[Supported versions](docs/start/install.md#supported-versions) says what CI runs on each.
- **Zabbix:** a 7.0, 7.4, or 8.0 server, and an API token if you use the API.

### Install

Pick what you need. Each package brings the ones it depends on.

| To | .NET package | PowerShell module |
| --- | --- | --- |
| Manage and query Zabbix through its API | `Community.Zabbix.Sdk` | `Community.Zabbix` |
| Send values, read agents, and ask a server for its status | `Community.Zabbix.Wire` | `Community.Zabbix` |
| Run a push or active agent | `Community.Zabbix.Agent` | `Community.Zabbix.Agent` (an active agent) |
| Run a passive agent, a proxy, a trapper, or a connector endpoint | `Community.Zabbix.Proxy` | `Community.Zabbix.Agent` (a passive agent), `Community.Zabbix.Proxy` (a proxy, and reading a connector's stream) |
| Keep unsent values in a database across restarts | `Community.Zabbix.Agent.Storage.EntityFrameworkCore` | |
| Load an agent's item keys from a folder | `Community.Zabbix.Agent.Plugins` | `Community.Zabbix.Agent` |
| Monitor the other .NET applications on an agent's host, with Zabbix templates for [the runtime](https://github.com/schroeder247/community-zabbix/tree/main/templates/dotnet-applications) and for [ASP.NET Core](https://github.com/schroeder247/community-zabbix/tree/main/templates/aspnetcore) | `Community.Zabbix.Agent.DotNet` | |
| Test code that calls the API with no Zabbix server: a fake API | `Community.Zabbix.Testing` | |
| Test code that runs an agent or sends values with no Zabbix server: a fake server | `Community.Zabbix.Testing.Server` | |

```bash
dotnet add package Community.Zabbix.Sdk --prerelease
dotnet add package Community.Zabbix.Wire --prerelease     # ZabbixWireClient, for the sample below
```

```powershell
Install-PSResource Community.Zabbix -Prerelease
```

To install from a GitHub release or from source, see [Install](docs/start/install.md).

### .NET: read a host and send a value

The API client needs the frontend's address and an API token; keep the token out of your source. The wire client sends
values to the server's trapper port, as `zabbix_sender` does.

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);
ZabbixHost host = await zabbix.Hosts["web-01"].GetAsync();
Console.WriteLine($"{host.HostName}: {host.Status}");

await using var wire = new ZabbixWireClient("zabbix.example");          // port 10051
ZabbixSenderResponse sent = await wire.SendAsync("web-01", new ZabbixItemKey<long>("app.requests"), 42);
Console.WriteLine($"processed {sent.Processed}, failed {sent.Failed}");
```

The host and a trapper item `app.requests` must exist on the server. [1. Your first program](docs/sdk/01-quickstart.md)
creates them and goes on to run an agent.

### PowerShell: connect, read and send

```powershell
Import-Module Community.Zabbix
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken (Read-Host -AsSecureString 'API token')
Get-ZbxHost -Name 'web-*' | Format-Table HostName, VisibleName, Status
Send-ZbxData -HostName web-01 -Key app.requests -Value 42 -Server zabbix.example
```

[1. Your first commands](docs/powershell/01-quickstart.md) walks through the same steps, and `Get-Help <command> -Examples`
shows every command at work.

## Learn

The documentation is two learning paths, each from the basics to the most advanced, with exercises:

| Path | For | Covers |
| --- | --- | --- |
| [The .NET path](docs/sdk/README.md) | C# developers | The API client and LINQ queries, sending values and discovery data, agents and custom items, stores, .NET application monitoring, proxies, listeners, configuration, TLS, telemetry and testing |
| [The PowerShell path](docs/powershell/README.md) | Zabbix administrators | Reading and managing objects, administration tasks, values, agents and proxies as shell sessions, and unattended scripts |

New to Zabbix? Start with [Zabbix concepts](docs/start/zabbix-concepts.md). To try everything with nothing to install, open
[a codespace](docs/start/lab.md#use-a-codespace): a lab server, the SDK and the modules. The [overview](docs/start/overview.md)
explains what each package and module is for, and the [documentation home](docs/README.md) lists every page.

## Support and contributing

One maintainer answers issues and pull requests, on a best-effort basis, with no guaranteed response time. To report a
vulnerability, follow [SECURITY.md](SECURITY.md) and don't open a public issue. To build and test the code, see
[CONTRIBUTING.md](CONTRIBUTING.md).

## License

Community Zabbix is licensed under the [Mozilla Public License 2.0](LICENSE). The license, the trademark notice, and the
disclaimer of warranty are explained in [License, trademark, and warranty](docs/LEGAL.md).
