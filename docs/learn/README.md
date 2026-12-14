<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Learn Community Zabbix

Learn the SDK or the modules from a first call to the most advanced things they do. Pick the path for how you work. Both start
from the same Zabbix concepts and the same lab server, and then go their own way.

| If you | Follow | You'll go from | To |
| --- | --- | --- | --- |
| Write C# and build .NET applications | [The .NET path](dotnet.md) | Creating a host and sending it a value | Agents, proxies, and listeners in production applications, with tests and telemetry |
| Administer Zabbix and write PowerShell scripts | [The PowerShell path](powershell.md) | Connecting and reading a host | Agents and proxies as shell sessions, configuration kept in files, and unattended scripts |

The PowerShell path has no C#: every page and section it sends you to is written for PowerShell.

## Start with the shared steps

1. **[Zabbix concepts](concepts.md):** the parts of a Zabbix installation, hosts, items, keys, and the two protocols, and which part of
   the SDK and the modules works with each. Skip it if you know Zabbix.
2. **[Run a lab server](lab.md):** a server of your own to try everything on. [A codespace](lab.md#use-a-codespace) runs one in your
   browser, with the SDK and the modules ready, and nothing to install.

## See the levels side by side

| Stage | .NET path | PowerShell path |
| --- | --- | --- |
| Beginner | [1. Make your first calls](dotnet.md#level-1-make-your-first-calls) | [1. Run your first commands](powershell.md#level-1-run-your-first-commands) |
| Beginner | [2. Manage Zabbix through the API](dotnet.md#level-2-manage-zabbix-through-the-api) | [2. Manage Zabbix objects](powershell.md#level-2-manage-zabbix-objects) |
| Intermediate | [3. Send, read, and watch values](dotnet.md#level-3-send-read-and-watch-values) | [3. Send, read, and watch values](powershell.md#level-3-send-read-and-watch-values) |
| Intermediate | [4. Run an agent in your application](dotnet.md#level-4-run-an-agent-in-your-application) | [4. Run agents and proxies](powershell.md#level-4-run-agents-and-proxies) |
| Advanced | [5. Ship it to production](dotnet.md#level-5-ship-it-to-production) | [5. Automate in production](powershell.md#level-5-automate-in-production) |
| Advanced | [6. Extend Zabbix](dotnet.md#level-6-extend-zabbix) | |

Every level has the same parts: what you'll learn, what to read in order, exercises to try with a hint or a solution, and a list to
check yourself against before you move on. Already know the basics? Read a level's *Check yourself* list, and start at the first level
whose list you can't tick off.

## Know which page to read

The paths tell you what to read and when. The pages they send you to are of four kinds, and each kind answers a different question:

| Kind | Answers | Where |
| --- | --- | --- |
| Walk-throughs | "Show me, step by step." | [Get started with the SDK](../GETTING-STARTED.md), [Get started with the PowerShell module](../../src/Zabbix.PowerShell/GETTING-STARTED.md), and these paths |
| Guides | "How do I do this task?" | [The guides](../INDEX.md#guides), one piece each, a task in each section, and the [samples](../../samples/README.md) |
| Reference | "What exactly does this take and return?" | The [.NET API reference](https://schroeder247.github.io/community-zabbix/api/), the [command reference](../reference/Community.Zabbix/README.md), and `Get-Help` |
| Background | "Why does it work this way?" | [Zabbix concepts](concepts.md), and for contributors, the [architecture](../design/architecture.md) and the [decision records](../adr/README.md) |

When something fails, read [Troubleshooting](../TROUBLESHOOTING.md) and [Known limitations](../KNOWN-LIMITATIONS.md).

> [!CAUTION]
> Provided "as is", without warranty of any kind: use at your own risk. The exercises create and delete objects on the server they
> connect to. Run them against a lab server, not production.
