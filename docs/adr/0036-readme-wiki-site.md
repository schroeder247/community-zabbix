<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0036. The README introduces, the wiki answers, the site teaches

- **Status:** Accepted; amended 2027-01-02 (comparisons, below)
- **Date:** 2026-12-18
- **Amends:** [0035](0035-documentation-structure.md) (§5: what the README and the wiki hold)

## Context

ADR 0035 made the site the single source and left the wiki a map of links. That kept the wiki correct, but gave a reader no
reason to open it. The README, at about 950 words, still repeated the install table and the learning paths. The overview
ended with 3,000 words of feature lists, which are looked up and not read. On the site, chapters had no sidebar, because one
table of contents served every page. The install pages also named feeds that hold no release yet.

## Decision

1. **Each place has one job.**

   | Place | Its strength | What it holds |
   | --- | --- | --- |
   | README | The first page a visitor sees, on one screen or two | What the project is, its four parts, one first session per language, and where to go next |
   | Wiki | Beside the code and the issues, small linked pages, a sidebar on every page, collapsible sections, diagrams | One task or question at a time: recipes, the cheat sheet, the map from Zabbix's own tools, version differences, common fixes, the FAQ, and how to get help |
   | Site | Search, navigation, themes, generated API pages | Teaching in order (the two paths), explanation, and the full reference |

2. **The wiki's pages are kept in `docs/wiki/`.** ADR 0035 rejected documentation in the wiki because a wiki is edited outside
   pull requests. Keeping the source here removes that objection: the same tests compile its C# samples, check its PowerShell
   parameters and resolve its links. `tools/Build-ZbxWiki.ps1` rewrites the links and writes the sidebar and footer, and
   `.github/workflows/wiki.yml` publishes them on a push to main. An edit made in the wiki is replaced.

3. **A wiki page answers, and links to the chapter that explains.** It doesn't teach, and it isn't on the site.

4. **The feature list is reference.** It moves from the overview to `docs/reference/features.md`. The overview keeps why the
   project exists, what each part is for, and a diagram of how the parts fit together.

5. **Each section of the site has its own `toc.yml`,** so a chapter shows its path in the sidebar.

## Consequences

- A fact can appear in a wiki page and in a chapter. The wiki states the short form and links to the chapter, which is the
  one to correct first.
- Links to a feature's heading in `docs/start/overview.md` move to `docs/reference/features.md`.
- The README and the install page say that no release is published. The first release changes both.

## Amendment (2027-01-02): comparisons

A reader often knows another way to do a task: a `zabbix_utils` script, or the JSON of a request. A page that serves such readers
shows both ways together, in a `czb-compare` block. The home page has one task, the guide from Python has thirteen, and the
LINQ chapter pairs queries with their requests.

- **One source for both places.** The block is plain Markdown in a `div`. GitHub shows its parts in order, and the site's script lays
  them out in two columns. docfx's own tabs (`#tab/`) were rejected: GitHub shows their syntax as broken headings, and a tab hides
  the version the reader knows.
- **The known version stays in view.** It keeps the left column. With more than two parts, buttons choose the right one, for the
  whole page and the next visit.
- **The paths keep one language each** ([0035](0035-documentation-structure.md)). A chapter compares C# with the request it sends, not
  with PowerShell.
