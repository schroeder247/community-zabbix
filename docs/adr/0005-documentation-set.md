<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0005. The documentation set is written for users; working notes stay out of the repository

- **Status:** Accepted; amended 2026-10-30 (guides, reference and a contributing section; below)
- **Date:** 2026-10-05
- **Amended by:** [0022](0022-testing.md): a testing guide and a test sample join the set.

## Context

While the SDK was being built, working notes (status lists, reviews, research, plans) sat beside the user documentation
under `docs/`, and comments in `src/` and `tools/` cited them. A review before the first release found that the comments
and the documentation spoke to the people who had built the code rather than to the people who would use it: a newcomer
could not tell which document to read, and an API summary often opened with a label instead of saying what the member
does.

## Decision

1. **The user-facing set** is small and current:

   | Document | For |
   | --- | --- |
   | `README.md` | What the SDK and the modules are, how to install them, a quick start, telemetry |
   | `docs/sdk/01-quickstart.md`, `docs/powershell/01-quickstart.md` | Walk-throughs for a .NET developer and a PowerShell user |
   | `CHANGELOG.md` | What a release adds and limits |
   | `docs/reference/known-limitations.md` | What does not work yet, and the deliberate limits |
   | `docs/TESTING.md`, `CONTRIBUTING.md` | Building, the test suites and the live lab; how to contribute |
   | `docs/design/` | The design for maintainers: architecture, decisions and rejected shapes, the platform survey, the PowerShell binding survey |
   | `docs/adr/` | The decisions that shape the repository |
   | `docs/README.md` | The map of the above |

2. **Working notes are not in the repository.** Status lists, reviews, research and plans stay outside it. What they lead
   to goes in: a fix with its test, a corrected page, or a decision record. The documents that describe the built system
   are in `docs/design/`: `architecture.md`, `decisions.md` (the decisions register), `platform-survey.md` and
   `powershell-binding.md`. Open items are in `docs/reference/known-limitations.md`, and the gates and environment facts
   in `docs/TESTING.md`.

3. **No process ids in source.** A comment in `src/` or `tools/` explains the code to a maintainer and, in a public
   `<summary>`, to a user in Microsoft's reference voice. It does not cite review or finding ids, review branches,
   session dates, waves, the design standard's section numbers, or working notes; it keeps the reason and the
   measured result. A citation of Zabbix's own source, of Microsoft documentation or of an RFC is not process and stays.
   A public summary does not open with a bold label. `DesignConformanceTests.Comments` scans the sources and fails
   naming each offending line.

## Consequences

- A reader of `main` sees only documents that are kept current.
- A change that alters behaviour updates the user document that describes it; a new limitation goes into
  `docs/reference/known-limitations.md` and the changelog, not into a status file.

## Amendment (2026-10-30): guides, reference and a contributing section

The README is a short quick start. The user documentation is `docs/`: the walk-throughs, ten guides under
`docs/guides/`, the cmdlet reference under `docs/reference/` (ADR 0004, amendment) and the known limitations, mapped by
`docs/README.md`. GitHub renders all of it, and the documentation site publishes the same pages with the .NET API
reference. The design documents and the ADRs are published under a Contributing section. The PowerShell module
contract moved from `src/Zabbix.PowerShell/README.md` to `docs/design/powershell-module.md`, and the PHP research note
was removed.
