<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0035. One site, two learning paths of numbered chapters

- **Status:** Accepted; amended 2026-12-18 (the site's theme, below)
- **Amended by:** [0037](0037-advanced-guides.md): the advanced guides in `docs/guides/`; [0036](0036-readme-wiki-site.md): what the README and the wiki hold (§5), and where the feature list lives
- **Date:** 2026-12-18
- **Amends:** [0011](0011-documentation-structure.md) (where the guides live) and [0030](0030-learning-paths.md) (the paths become chapters rather than pages over the guides)

## Context

ADR 0030 laid two learning paths over the existing guides: each path was a page of links into `docs/guides/`, and each
guide served both readers. That left the reader with three entry points for the same material (the guides, the two path
pages and `docs/GETTING-STARTED.md`), a 7,000-word API guide whose happy path sat behind its edge cases, a PowerShell
section at the end of nearly every SDK guide, and a root README that repeated much of the overview. The documentation
was accurate but hard to follow from start to finish: a reader could not tell which page came next, or why a part of the
project existed before reading how to use it.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Diátaxis](https://diataxis.fr/) | Tutorials, how-to guides, reference and explanation serve different needs and should not be mixed on one page | §1, §4 |
| [Microsoft Learn learning paths](https://learn.microsoft.com/training/) | A path is an ordered set of modules; each module states its goal, teaches in units, and ends with exercises and a knowledge check | §2 |
| [Pester quick start](https://pester.dev/docs/quick-start), [dbatools getting started](https://dbatools.io/getting-started/) | A PowerShell project's first page is a runnable session, not a tour of the feature list | §2, §5 |
| [GitHub wikis](https://docs.github.com/communities/documenting-your-project-with-wikis/about-wikis) | A wiki is a separate repository, edited outside pull requests | §5 |

## Decision

1. **One site is the single source.** Every page lives under `docs/` and is published by `.github/workflows/docs.yml` to
   GitHub Pages. The layout is:

   | Folder | Holds |
   | --- | --- |
   | `docs/start/` | Overview, Zabbix concepts, install, lab server: what both paths share |
   | `docs/sdk/` | The .NET path: `README.md` and the chapters `01-*.md` to `16-*.md` |
   | `docs/powershell/` | The PowerShell path: `README.md` and the chapters `01-*.md` to `08-*.md` |
   | `docs/reference/` | Troubleshooting, known limitations, glossary, bundled items and the generated cmdlet reference |
   | `docs/adr/`, `docs/design/` | The design and the decisions (ADR 0005) |

   `docs/generator-diagnostics.md` stays where it is: the analyzers' help links are compiled into released assemblies.

2. **A chapter has one shape.** Its header names the path, its number, its level and the chapter before it. It opens with
   *Why it's included* (the problem the part solves) and *What it can do* (a table of tasks), then *Start here*, the
   content, *Try it* (exercises with a hint and a solution), *Check yourself* and *Next*. The .NET path runs from the API
   client through LINQ, the API at scale, the wire client, agents, custom items, stores, applications, proxies,
   listeners, configuration, TLS, telemetry and testing. The PowerShell path runs from a first session through reading,
   managing objects, administration, values, agents, proxies and automation.

3. **Each path holds only its own language.** A PowerShell section does not appear in a .NET chapter, and the PowerShell
   path contains no C# (ADR 0030 §3). A topic both paths need, such as sending discovery data, has a chapter section in
   each.

4. **Reference is not taught.** Pages a reader looks things up in (troubleshooting, limitations, the glossary, the
   bundled items, cmdlet help) sit under `docs/reference/` and are linked from chapters, not repeated in them.

5. **The README and the wiki point to the site.** The root README keeps the status, the install table and one runnable
   snippet per language, then links to the paths. The wiki holds no documentation: `tools/Build-ZbxWiki.ps1` writes its
   home page and sidebar from `toc.yml`, and `.github/workflows/wiki.yml` publishes them on every push to main.

6. **The PowerShell samples are checked like the C# ones.** `DocumentedParametersTests` reads every PowerShell block in
   the documentation and fails when a command's parameter does not exist or an enum argument is not a member; the C#
   blocks keep compiling under `DocumentationTests`, and `tools/Test-ZbxLearningPath.ps1` runs the PowerShell path's
   solutions against a live server.

## Rejected

- **Keep the guides and link paths over them (ADR 0030).** It kept one page per topic, but every guide had to serve two
  readers and two levels, and the order a reader should follow lived only on the path page.
- **Documentation in the wiki.** A wiki is edited outside pull requests, so its pages escape the compile and link tests.

## Consequences

- Old links into `docs/guides/`, `docs/learn/`, `docs/GETTING-STARTED.md`, `docs/FEATURES.md` and `docs/INDEX.md` break;
  the package READMEs and templates link to the new pages.
- A new feature's documentation goes into the chapter whose part it extends, with a task row under *What it can do* and,
  where it fits, an exercise.
- The wiki's navigation can't drift from `toc.yml`; publishing it needs the wiki's first page to exist.

## Amendment (2026-12-18): the site's theme

A small docfx template, `docs/_template/community-zabbix`, sits on top of docfx's modern one. It shares its layout with
the Community NetBrain site and takes its colours from Zabbix: the red as the accent, the frontend's blue for links, and
the severity colours on the edge of each alert. The logo is the project's own icon as a vector (`assets/logo.svg`), never
Zabbix's. The template lives under `docs/` because `templates/` holds the Zabbix templates that ship in a release.
