<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# .NET applications by SDK agent

Zabbix templates for the .NET applications on a host, read by an agent built with the Community Zabbix SDK
(`Community.Zabbix.Agent.DotNet`, `AddDotNetApplications`). They're in Zabbix's 7.0 export format, which Zabbix 7.0, 7.4 and
8.0 import.

| File | Template | Checks |
| --- | --- | --- |
| `template_dotnet_applications_sdk_agent_active.yaml` | .NET applications by SDK agent active | Zabbix agent (active): an active agent |
| `template_dotnet_applications_sdk_agent.yaml` | .NET applications by SDK agent | Zabbix agent: a passive agent the server polls |

Import one in Data collection → Templates → Import, and link it to the host the agent answers for. Each .NET application
the agent finds gets its CPU and memory, the GC, the thread pool, lock contentions, exceptions, JIT and assemblies, and six
triggers; one more trigger reads the health of the agent's own application. One template dashboard shows every application:
a line each on its Overview page, and a graph each on its Applications page. Zabbix's own agents don't answer these keys.

The files are generated from `tests/Zabbix.Tests/DotNetTemplate.cs` by `tools/regenerate-templates.sh`: change the generator,
not the files. Each release attaches them.

[The guide](https://github.com/schroeder247/community-zabbix/blob/main/docs/sdk/10-dotnet-applications.md) gives the items,
the triggers and their macros, the dashboard, and what each runtime gives.

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
