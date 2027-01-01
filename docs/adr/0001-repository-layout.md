<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0001. Repository layout: the SDK is the root, one product in a standard .NET layout

- **Status:** Accepted; amended 2026-11-30 (`templates/`, below)
- **Date:** 2026-10-05

## Context

Until 2026-10-05 the working tree held two products side by side: an earlier, unreleased line (26.x) at the root, and
the SDK, whose first public release is 1.0.0, in a subdirectory.

The split cost something on every change: every path in the product carried a prefix; CI built and tested the frozen line
on three operating systems on every push although nothing in it changed; the release workflow, the docs workflow and
Dependabot ran from a subdirectory; the docs site published two API references; and a reader arriving at the root found
the older product first.

## Decision

1. The 26.x line is not part of this repository: no tag, no branch, no dependency updates and no releases. It was never
   in production, so nothing migrates from it.
2. The SDK is the repository root, laid out as a standard .NET repository: `src/` (the libraries, the generator,
   the PowerShell module), `tests/` (the test projects, the podman lab, the Pester live suite, and the analyzer probe
   under `tests/probes/`), `tools/`, `schema/`, `docs/`, `assets/` (the package icon), `Zabbix.slnx`, `global.json` and the
   `Directory.Build.*` files. The README holds the legal sections (warranty disclaimer, trademark notice, licence
   summary).
3. The tests that compared the PowerShell modules with the 26.x module left with that line. The lab functions (the servers
   from the environment contract, their tokens, the leak sweep) live in `tests/lab/Lab.psm1`, which the Pester live suite
   and `live.sh` import.
4. CI builds, tests, formats and packs the root solution only (job `build`).

## Consequences

- Paths have no product prefix: `docs/X`, `src/…`.
- The analyzer probe moved under `tests/`, so the test-only `.editorconfig` section is scoped to the test projects
  (`[tests/Zabbix*/**.cs]`) and the probe imports the root `Directory.Build.props` directly: it is still analysed as a
  library, as the rules it proves require.
- One solution, one API reference (`api/`), one changelog: the docs site, Dependabot and the release workflow run from
  the root.

## Amendment (2026-11-30): `templates/`

[ADR 0016](0016-dotnet-application-monitoring.md) ships Zabbix templates. They live in `templates/` at the root, a
folder for each template with its passive and active variants (`templates/dotnet-applications/`), as Zabbix's own
repository keeps them. The test project
generates the YAML (`tools/regenerate-templates.sh`), a repository test holds the files to the generator, and each
release attaches them.
