<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# The PowerShell path

This path teaches the three PowerShell modules, from a first command to agents, proxies and unattended scripts. You
don't need to know C#. Each chapter explains why its commands are included and what they can do, then shows how to use
them, with exercises to run against a lab server.

> [!NOTE]
> Writing a .NET application rather than scripts? Follow [the .NET path](../sdk/README.md) instead.

## Before you start

- You use PowerShell: variables, the pipeline, `Get-Help` and `-WhatIf`.
- You have PowerShell 7.6 or later.
- You have a Zabbix 7.0, 7.4 or 8.0 server you may change. To run one, see [Run a lab server](../start/lab.md).
- New to Zabbix? Read [Zabbix concepts](../start/zabbix-concepts.md) first.

## The chapters

| Chapter | What it covers | Module |
| --- | --- | --- |
| [1. Your first commands](01-quickstart.md) | Connect, create a host and an item, send a value, read it back, and clean up | `Community.Zabbix` |
| [2. Connect and read](02-connect-and-read.md) | Connections to one or several servers, and reading any object | `Community.Zabbix` |
| [3. Manage objects](03-manage-objects.md) | Create, change and remove objects through the pipeline, in batches, with previews | `Community.Zabbix` |
| [4. Administration tasks](04-admin-tasks.md) | Maintenance, problems, templates, users, configuration files, and any API method | `Community.Zabbix` |
| [5. Send, read and watch values](05-values.md) | Send values and discovery data, read history, watch values, and ask the server | `Community.Zabbix` |
| [6. Agents](06-agents.md) | Run an agent in your session, and answer item keys with scriptblocks | `Community.Zabbix.Agent` |
| [7. Proxies and connectors](07-proxies.md) | Run a proxy in your session, and read a connector's stream | `Community.Zabbix.Proxy` |
| [8. Automation](08-automation.md) | Unattended scripts: parallel runspaces, retries, TLS, logs and telemetry | all three |

Chapters 1 to 5 are for administrators who manage Zabbix. Chapters 6 and 7 turn a shell into an agent or a proxy.
Chapter 8 applies to every script you schedule.

## How each chapter works

- **Why it's included** and **What it can do** open every chapter.
- **Try it** has exercises with solutions. The repository runs every solution, in order, against a live Zabbix server,
  so they work as written.
- **Check yourself** lists what you should be able to do before you move on.

Every command also has worked examples in the shell, `Get-Help <command> -Examples`, and the modules' concept topics are
help topics too, such as `Get-Help about_Community.Zabbix_Pipeline`.

> [!CAUTION]
> Provided "as is", without warranty of any kind: use at your own risk. The exercises create and delete objects on the server they
> connect to. Run them against a lab server, not production.
