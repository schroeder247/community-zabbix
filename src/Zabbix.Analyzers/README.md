<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# The SDK's analyzers

This project builds the Roslyn analyzers that check code written against the SDK, such as a call that the Zabbix version you target
doesn't have. It has no package of its own: the analyzers ship inside `Community.Zabbix.Api`, so every project that references the
SDK runs them. Contributors work on it; people who use the SDK read its diagnostics.

- Reading a warning: [Analyzer diagnostics](../../docs/analyzer-diagnostics.md) explains each `ZBX2xxx` rule and its fix.
- Working on a rule: [the architecture](../../docs/design/architecture.md) and [Contributing](../../CONTRIBUTING.md).

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
