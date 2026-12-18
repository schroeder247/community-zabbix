<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0030. Two learning paths over the same pages

- **Status:** Accepted
- **Date:** 2026-12-11
- **Amends:** [0005](0005-documentation-set.md) and [0011](0011-documentation-structure.md) (what the user-facing set holds)
- **Amended by:** [0035](0035-documentation-structure.md): the paths become numbered chapters that hold the material, rather than pages of links over the guides.

## Context

The documentation had two walk-throughs, sixteen guides, three command references, seven help topics, and twenty-four samples, each
correct and tested. It had no route through them. A reader who finished a walk-through met a flat list of guides, "in order", that
ran from the API client to PowerShell, and nothing said which guide to read for a skill, what to try, or when they knew enough to
go on.

The set serves two readers. A .NET developer writes C# against the SDK. A Zabbix administrator scripts the modules, and doesn't read
C#. Fifteen of the sixteen guides are written for the developer, each with a closing section for PowerShell, so an administrator who
followed the list read C# to reach the few lines meant for them. Neither reader had a page that explained Zabbix itself: hosts,
items, keys, and the two protocols were explained in passing, where a guide needed them, and a lab server was at the end of the .NET
walk-through only.

## What the sources say

| Source | Rule | What it decides |
| --- | --- | --- |
| [Diátaxis](https://diataxis.fr/start-here/), its [map](https://diataxis.fr/map/), and [tutorials](https://diataxis.fr/tutorials/) | Four kinds of page: tutorials, how-to guides, reference, and explanation. A reader enters anywhere and cycles through them; a tutorial is one reliable route that links to explanation rather than holding it. Basic and advanced aren't the same split as tutorial and how-to. | A path sequences the existing pages of every kind and copies none. The landing page says which kind of page answers which question. |
| [Microsoft Learn content types](https://learn.microsoft.com/training/support/learn-content-types) | A learning path is an ordered set of modules that build on one another, each with its objectives, exercises, and a knowledge check | Levels in order, each with what you'll learn, what to read, exercises, and a check |
| [Kubernetes page content types](https://kubernetes.io/docs/contribute/style/page-content-types/) and [Kubernetes Basics](https://kubernetes.io/docs/tutorials/kubernetes-basics/) | A tutorial states its objectives, what to have before you begin, and what's next | *What you'll learn*, *Before it*, and a path's *Go further* |
| [PowerShell 101](https://learn.microsoft.com/powershell/scripting/learn/ps101/01-getting-started) and its [deep dives](https://learn.microsoft.com/powershell/scripting/learn/deep-dives/overview) | Chapters for administrators that end with review questions, and deeper topics after them | *Check yourself*, and the PowerShell path's order |
| [AWS SDK for .NET](https://docs.aws.amazon.com/sdk-for-net/), [AWS Tools for PowerShell](https://docs.aws.amazon.com/powershell/latest/userguide/pstools-welcome.html), and their [shared reference](https://docs.aws.amazon.com/sdkref/latest/guide/overview.html); the [Azure SDK for .NET](https://learn.microsoft.com/dotnet/azure/sdk/azure-sdk-for-dotnet) beside [Azure PowerShell](https://learn.microsoft.com/powershell/azure/get-started-azureps) | A guide for the SDK, a guide for the PowerShell tools, and the concepts both share | One path per reader, after one shared concepts page and one shared lab |
| [Microsoft Graph PowerShell](https://learn.microsoft.com/powershell/microsoftgraph/overview) | The modules are introduced as an administrator's tool, on their own terms | The PowerShell path names no C# type and links only to PowerShell pages, help topics, and the PowerShell sections of the guides |
| [GitHub's Markdown](https://docs.github.com/get-started/writing-on-github/getting-started-with-writing-and-formatting-on-github/basic-writing-and-formatting-syntax), [diagrams](https://docs.github.com/get-started/writing-on-github/working-with-advanced-formatting/creating-diagrams), and [collapsed sections](https://docs.github.com/get-started/writing-on-github/working-with-advanced-formatting/organizing-information-with-collapsed-sections) | Alerts, Mermaid, and `<details>` render on GitHub, and alerts and Mermaid render in docfx's modern template too | The paths use only these, so they read the same on GitHub and on the site. A hint or a solution sits in `<details>`, so a reader tries first. |

## Decision

1. **`docs/learn/` holds the paths.** Its `README.md` asks which reader you are and sets the levels side by side. `concepts.md`
   explains Zabbix without code, and maps each part to the SDK's class and the modules' commands. `lab.md` runs a lab server, and
   replaces the .NET walk-through's section. `dotnet.md` has six levels and `powershell.md` five.
2. **A level has four parts:** what you'll learn, what to read in order, exercises with a hint or a solution, and a list to check
   yourself against. Its stage, beginner, intermediate, or advanced, is a label, not a gate: a reader who can tick a level's list
   starts at the next.
3. **A path sequences; it doesn't teach twice.** It links to the walk-throughs, the guides' sections, the samples, the help topics,
   and the command reference. The .NET path holds no C# and its hints name the section with the code, so every sample a reader
   copies is one the build compiles. The PowerShell path's solutions use only commands and parameters the command reference shows.
4. **Each walk-through is its path's first level,** and ends by pointing to the second.
5. **Templates are configuration, apart from agents.** The paths teach templates where they teach configuration: managing
   objects, and configuration kept in files. An agent level teaches answering keys only. Where an exercise needs an item on the
   server for an agent's key, it creates the item as configuration, with `Community.Zabbix` or the API, apart from the agent,
   and no exercise has an agent create a template or the items that ask for its keys.
6. **The tests read `docs/learn/`.** `DocumentationTests` compiles any C# sample there and resolves every link and heading, as it
   does for the guides.
7. **The PowerShell path's solutions run against every lab server.** `tools/Test-ZbxLearningPath.ps1` runs them in the path's
   order, as a reader does in one shell, and checks what each does: the hosts it created, the value an agent answered, the
   drift a comparison found. It's `live.sh`'s `learn` suite, so CI's nightly and on-demand `live` job runs it on 7.0, 7.4,
   and 8.0. Every name an exercise creates starts with `lab-` or `Lab`, which the runner gives a `zbx-it-` prefix of its own.
8. **A codespace is the lab.** `.devcontainer/` defines one environment for both paths: the SDK `global.json` pins, PowerShell
   7.6 and the three modules installed by name, and a Zabbix 7.0 LTS server, its frontend, and its database, the images
   `tests/lab/zabbix-7.0.yaml` pins, in the workspace's network namespace. The paths' addresses, `http://localhost:8080/` and
   `localhost:10051`, work there as written, and the start makes an API token and sets the variables the samples read. The lab
   page opens it with GitHub's [Codespaces badge](https://docs.github.com/codespaces/setting-up-your-project-for-codespaces/setting-up-your-repository/facilitating-quick-creation-and-resumption-of-codespaces).
9. **Single-file programs are the first code.** `samples/SingleFile/` holds programs of one file each, which `dotnet run` builds
   with no project ([file-based apps](https://learn.microsoft.com/dotnet/core/sdk/file-based-apps)), each naming its library with
   `#:project`. They take the samples' rules through a `Directory.Build.props` of their own, which gives each a lock file named
   after it, and CI builds every one in locked mode.

## Rejected

- **A documentation site for each reader.** Two sites would copy the concepts, the lab, and the troubleshooting, and one maintainer
  would keep both current. One set, with two routes through it, keeps each fact in one place.
- **Language tabs on every page.** docfx's tabs don't render on GitHub, and a guide that showed every task in both languages would
  double what's tested. Tabs may suit a shared concepts page later; the concepts page has no code, so it needs none.
- **A codespace for each path.** GitHub documents no link that opens a codespace with a chosen configuration, only a dropdown
  on the creation page, and both paths need the same SDK, since the modules build from source until a release, and the same
  server. One configuration, opened by one badge, serves both.
- **The samples as file-based apps.** The samples are projects in the solution, which the build compiles and the tests read; a
  single-file program is a way in, and the project samples stay what a reader copies into an application.
- **Notebooks.** Polyglot Notebooks is [deprecated](https://github.com/dotnet/interactive), and a notebook needs a server CI doesn't
  have.
- **Time estimates.** How long a level takes depends on how much of Zabbix the reader knows, and an estimate no one measured is
  wrong for most readers.

## Consequences

- A guide, a section, or a sample that teaches a skill gets a place in a level, or the path says where it fits. A renamed heading
  that a path links to fails the build's tests.
- A PowerShell feature is documented where an administrator reads: the PowerShell guide, a help topic, the command reference, or a
  guide's PowerShell section. The PowerShell path never sends a reader to C#.
- A change that breaks a PowerShell exercise, in the path or in a command, fails the nightly `live` job, which names the
  exercise. An exercise added to the path needs a check in the runner when writing no error isn't proof that it worked.
