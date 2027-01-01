<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Get help and contribute

## Get help

1. Look in [Fix a problem](Fix-a-problem.md) and the [FAQ](FAQ.md).
2. Search the [documentation site](https://schroeder247.github.io/community-zabbix/).
3. Search the [open and closed issues](https://github.com/schroeder247/community-zabbix/issues?q=is%3Aissue).
4. [Open an issue](https://github.com/schroeder247/community-zabbix/issues/new/choose).

A useful report has:

- [ ] The version of the package or module
- [ ] The Zabbix version
- [ ] The smallest script or program that shows the problem
- [ ] The full error, with tokens and keys taken out

> [!WARNING]
> Found a vulnerability? Follow [the security policy](../../SECURITY.md), and don't open a public issue.

One maintainer answers issues, on a best-effort basis.

## Improve a page

This wiki is kept in the repository, so every change is reviewed and every sample is checked. An edit made in the wiki itself is
replaced at the next publish.

| To change | Edit |
| --- | --- |
| A wiki page | [`docs/wiki/`](https://github.com/schroeder247/community-zabbix/tree/main/docs/wiki) |
| A chapter or a reference page | [`docs/`](https://github.com/schroeder247/community-zabbix/tree/main/docs) |
| A command's help | Its doc comments, in [`src/`](https://github.com/schroeder247/community-zabbix/tree/main/src) |

Open a pull request with the change. The wiki updates when it's merged.

## Add a recipe

A good recipe solves one task, runs as it is against a lab server, and links to the chapter that explains it. Put it under the
heading it belongs to in [PowerShell recipes](PowerShell-recipes.md) or [.NET recipes](DotNet-recipes.md).

## Change the code

[Contributing](../../CONTRIBUTING.md) covers building, testing and pull requests.
