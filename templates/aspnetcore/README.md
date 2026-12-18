<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ASP.NET Core by SDK agent

Zabbix templates for the ASP.NET Core applications on a host, read by an agent built with the Community Zabbix SDK
(`Community.Zabbix.Agent.DotNet`, `AddDotNetApplications`). They're in Zabbix's 7.0 export format, which Zabbix 7.0, 7.4 and
8.0 import.

| File | Template | Checks |
| --- | --- | --- |
| `template_aspnetcore_sdk_agent_active.yaml` | ASP.NET Core by SDK agent active | Zabbix agent (active): an active agent |
| `template_aspnetcore_sdk_agent.yaml` | ASP.NET Core by SDK agent | Zabbix agent: a passive agent the server polls |

Import one in Data collection → Templates → Import, and link it to the host the agent answers for, beside the
[.NET applications](../dotnet-applications/README.md) template or alone. Each application that serves HTTP through ASP.NET
Core 8 or later gets its requests, 5xx responses and durations, active requests and Kestrel's connections, queues and
rejections; each route it serves gets its requests, 5xx responses and durations. One item reads every application at once
through the agent's `dotnet.app.get` key, and two rules discover the applications and their routes from it. Zabbix's own
agents don't answer these keys.

An attached application's runtime tracks 20 histogram series by default, shared by every histogram it publishes: raise the
agent's `MaxHistograms` to see more routes, at a cost in the application's memory.

The files are generated from `tests/Zabbix.Tests/AspNetCoreTemplate.cs` by `tools/regenerate-templates.sh`: change the
generator, not the files. Each release attaches them.

[The guide](https://github.com/schroeder247/community-zabbix/blob/main/docs/sdk/10-dotnet-applications.md#aspnet-core) gives
the items, the triggers and their macros, the dashboard, and what an attached application gives.

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
