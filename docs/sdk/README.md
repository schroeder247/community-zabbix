<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# The .NET path

This path teaches the SDK from a first program to proxies and listeners in production. Each chapter covers one part of
the SDK: why it is included, what it can do, how to use it, and exercises to check what you learned. Read the chapters in
order, or start at the first one whose *Check yourself* list you can't complete.

> [!NOTE]
> Manage Zabbix from scripts rather than C#? Follow [the PowerShell path](../powershell/README.md) instead.

## Before you start

- You write C# and know `async` and `await`.
- You have the .NET 10 or .NET 11 SDK.
- You have a Zabbix 7.0, 7.4 or 8.0 server you may change. To run one, see [Run a lab server](../start/lab.md).
- You can add the packages. No release has been published yet, so until 1.0.0-rc.1 is, a `dotnet add package` line on these
  pages finds no version: [use your own build](../start/install.md#use-your-own-build), and name its version
  (`--version 1.0.0-rc.1`) where a page writes `--prerelease`.
- New to Zabbix? Read [Zabbix concepts](../start/zabbix-concepts.md) first. It explains hosts, items, keys and the two
  protocols the chapters build on.

### Fast-track by goal

| Goal | Start with | Also useful |
| --- | --- | --- |
| Manage hosts, items, and templates via the API | Chapters 1–4 | [.NET recipes](https://github.com/schroeder247/community-zabbix/wiki/DotNet-recipes) |
| Push application metrics or run an embedded agent | Chapters 5, 7–10 | [Choose a package](https://github.com/schroeder247/community-zabbix/wiki/Choose-a-package) |
| Run a custom proxy or trapper/connector listener | Chapters 11–12 | [Advanced guides](../guides/README.md) |
| Harden for production and write automated tests | Chapters 13–16 | [Specifications](../specs/README.md) |
| Migrate existing Python (`zabbix_utils` / `pyzabbix`) scripts | [From Python to C# and PowerShell](../guides/from-python-to-csharp-and-powershell.md) | [.NET recipes](https://github.com/schroeder247/community-zabbix/wiki/DotNet-recipes) |

## The chapters

### Beginner: manage Zabbix through its API

| Chapter | What it covers | Package |
| --- | --- | --- |
| [1. Your first program](01-quickstart.md) | Create a host and an item, send a value, read it back, and run an agent | `Community.Zabbix.Sdk`, `Community.Zabbix.Wire` |
| [2. The API client](02-api-client.md) | Connect, authenticate, read, create, update and delete any API object, and handle errors | `Community.Zabbix.Sdk` |
| [3. Query with LINQ](03-linq-queries.md) | Write reads as typed queries that compile to one request, and act on what they select | `Community.Zabbix.Sdk` |
| [4. The API at scale](04-api-at-scale.md) | Large reads, batches of writes, JSON-RPC batches, backfilling history, and configuration import and export | `Community.Zabbix.Sdk` |

### Intermediate: move monitoring data and run agents

| Chapter | What it covers | Package |
| --- | --- | --- |
| [5. The wire client](05-wire-client.md) | Send values and discovery data, read agents, and ask a server for its status | `Community.Zabbix.Wire` |
| [6. Read and watch values](06-read-and-watch-values.md) | Read latest values and history by host and key, and watch them change | `Community.Zabbix.Sdk` |
| [7. Agents](07-agents.md) | Run a push, active or passive agent inside your application | `Community.Zabbix.Agent`, `Community.Zabbix.Proxy` |
| [8. Custom items](08-custom-items.md) | Answer item keys of your own, discovery included, with handlers, providers and plugins | `Community.Zabbix.Agent`, `Community.Zabbix.Agent.Plugins` |
| [9. Stores](09-stores.md) | Keep values until the server has them, in memory, a file or a database | `Community.Zabbix.Agent`, `Community.Zabbix.Agent.Storage.EntityFrameworkCore` |
| [10. .NET applications](10-dotnet-applications.md) | Monitor every .NET process on a host with no code in them | `Community.Zabbix.Agent.DotNet` |

### Advanced: extend Zabbix and run in production

| Chapter | What it covers | Package |
| --- | --- | --- |
| [11. Proxies](11-proxies.md) | Run active and passive proxies, with checks and data of your own | `Community.Zabbix.Proxy` |
| [12. Listeners](12-listeners.md) | Relay values from senders, and receive a connector's stream | `Community.Zabbix.Proxy` |
| [13. Configuration](13-configuration.md) | Bind every component from `appsettings.json`, and read `zabbix_agentd.conf` | all |
| [14. TLS and PSK](14-tls-and-psk.md) | Encrypt every Zabbix protocol connection | `Community.Zabbix.Wire` |
| [15. Telemetry](15-telemetry.md) | Logs, traces and metrics through OpenTelemetry, with secrets redacted | all |
| [16. Test your code](16-testing.md) | Test code that uses the SDK without a server | `Community.Zabbix.Testing`, `Community.Zabbix.Testing.Server` |

## How each chapter works

- **Why it's included** and **What it can do** open every chapter: the problem the part solves, and a table of its tasks
  with links into the chapter.
- **Start here** is the shortest working example. The sections after it cover each task.
- **Clean up** closes a chapter that leaves objects on the server, after its exercises, and deletes them. Chapters 2 to 4 share
  the hosts chapter 2 creates, and chapter 4 deletes them. Chapters 5 to 9 share the host `web-01`, which chapter 5 creates and
  chapter 9 deletes. The other chapters only read the server, or delete what they create where they create it.
- **The C# samples** come in two kinds. A sample that creates its own client, agent, proxy or host is a whole `Program.cs`, and
  lists every `using` line it needs, `using Community.Zabbix;` among them. Every other sample is a fragment that continues the
  chapter's first program: it uses that program's variables and `using` lines, the `zabbix` client and `using Community.Zabbix;`
  among them, and shows only the `using` lines it adds. Both assume a project from `dotnet new console`, whose implicit usings
  cover `System`, `System.Collections.Generic`, `System.IO`, `System.Linq`, `System.Net.Http`, `System.Threading` and
  `System.Threading.Tasks`; a sample that builds a `WebApplication` assumes one from `dotnet new web`. A sample that declares a
  class is a file of the same project, and later samples use it. A name in camel case that a sample doesn't declare, such as
  `token`, `hostIds` or `cancellationToken`, stands for a value of your own.
- **A solution** assumes nothing of your own. A block that creates its client or agent is a whole `Program.cs`. A block that
  doesn't continues the solution's earlier blocks, or your program with its `zabbix` client.
- **The names** `zabbix.example` and `zbx-server-01` stand for your server. On the [lab server](../start/lab.md), the
  frontend is `http://localhost:8080/`, the trapper is `localhost:10051`, and an agent's server is `localhost`.
- **Try it** has exercises. Each has a hint, and most have a solution. Every C# sample on these pages is compiled by the
  repository's tests as described here, so it matches the current API and names every `using` line it needs.
- **Check yourself** lists what you should be able to do before you move on.

The [samples](../../samples/README.md) are complete programs, one task each, and the
[single-file samples](https://github.com/schroeder247/community-zabbix/tree/main/samples/SingleFile) run with `dotnet run`
and no project.

## When something goes wrong

[Troubleshooting](../reference/troubleshooting.md) explains each error and how to turn on logging, and
[Known limitations](../reference/known-limitations.md) lists what the SDK doesn't do.

> [!CAUTION]
> Provided "as is", without warranty of any kind: use at your own risk. The exercises create and delete objects on the server they
> connect to. Run them against a lab server, not production.
