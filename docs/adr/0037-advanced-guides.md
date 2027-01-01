<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0037. Advanced guides beside the chapters

- **Status:** Accepted
- **Date:** 2026-12-22
- **Amends:** [0035](0035-documentation-structure.md) (§1: the site's folders; its consequence that new documentation goes into a chapter)

## Context

A chapter teaches one part of the SDK. Some of what the SDK makes possible only shows when parts are combined: a proxy, a
discovery rule and an action together turn a check of one's own into Zabbix hosts. That material fits no single chapter, and
chapter 11 already runs long. ADR 0035 removed `docs/guides/` because each guide served two readers and repeated the chapters.

## Decision

1. **`docs/guides/` holds advanced guides,** in the sense [Diátaxis](https://diataxis.fr/) gives a how-to guide: each solves one
   real problem for a reader who knows the chapters.
2. **A guide opens with why,** including when not to do it, then how it works, whole programs, what the reader sees, what to add
   before production, and a clean-up.
3. **A guide doesn't teach a part.** It links to the chapter that does. What a server was seen to do is stated with its version.
4. **The guides are C#,** with PowerShell where a guide's subject is used from both. The same tests as the chapters' compile their
   samples, look up their members, check their commands' parameters and resolve their links.

## Consequences

- A new feature's documentation still goes into its chapter. A guide is for a problem that takes several.
- The guides' programs are compiled by the tests, but only a run against a lab server shows that they work. No runner does that yet.
