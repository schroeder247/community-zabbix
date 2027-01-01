<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# The API generator

This project is the source generator that writes the Zabbix API's enums, records, requests and clients, and the PowerShell commands
for them, from `schema/zabbix-api.json` while the repository builds. It's never published, and only projects in this repository
reference it. Contributors work on it.

- The input: [how the schema is extracted](../../tools/ZabbixApiExtract/README.md).
- Reading a build error: [Generator diagnostics](../../docs/generator-diagnostics.md).
- Where it fits: [the architecture](../../docs/design/architecture.md).

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
