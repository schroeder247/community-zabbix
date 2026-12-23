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
- You have the modules. No release has been published yet, so until 1.0.0-rc.1 is, [build them from
  source](../start/install.md#from-source) or use the lab's codespace, which has them installed.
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
- **Start here** in chapters 2 to 7 connects and creates the few objects the chapter's samples work on, and **Clean up**, after
  the exercises, removes them, so each chapter runs on its own. Chapters 1 and 8 clean up in their own steps.
- **The names** `https://zabbix.example/` and `zabbix.example:10051` stand for your server's frontend and trapper. On the
  [lab server](../start/lab.md), they are `http://localhost:8080/` and `localhost:10051`, and the exercises' solutions use
  those.
- The output shown after a sample is from a Zabbix 7.0 lab server. Your ids, clocks and counts differ.
- **Try it** has exercises with solutions. The repository runs every solution, and every sample of chapters 1 to 5, in order
  against a live Zabbix server, so they work as written.
- **Check yourself** lists what you should be able to do before you move on.

## Look things up

| You want | Go to |
| --- | --- |
| A command's parameters and worked examples | `Get-Help <command> -Examples` in the shell, or the command reference: [Community.Zabbix](../reference/Community.Zabbix/README.md), [Community.Zabbix.Agent](../reference/Community.Zabbix.Agent/README.md), [Community.Zabbix.Proxy](../reference/Community.Zabbix.Proxy/README.md) |
| The command for a task, when you don't know its name | The task tables that open each chapter, the command reference's "Commands by task", [Commands for administration](04-admin-tasks.md#commands-for-administration), or `Get-Command -Module Community.Zabbix -Noun *Problem*` |
| A concept, such as the pipeline or filters | The modules' help topics, such as `Get-Help about_Community.Zabbix_Pipeline`. `Get-Help about_Community.Zabbix*` lists them, one for each module among them. |
| What a command's examples need before they run, and how to remove it again | `Get-Help about_Community.Zabbix_Examples` |
| A short recipe to copy | [PowerShell recipes](https://github.com/schroeder247/community-zabbix/wiki/PowerShell-recipes) and the [cheat sheet](https://github.com/schroeder247/community-zabbix/wiki/Cheat-sheet) in the wiki |
| An error's meaning | [Troubleshooting](../reference/troubleshooting.md) |

> [!CAUTION]
> Provided "as is", without warranty of any kind: use at your own risk. The exercises create and delete objects on the server they
> connect to. Run them against a lab server, not production.
