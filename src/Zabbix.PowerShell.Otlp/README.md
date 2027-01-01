<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# OTLP export for the PowerShell modules

This project builds the assembly that sends the PowerShell modules' telemetry to an OpenTelemetry collector. It isn't a package: it
ships in the folder of the module `Community.Zabbix`, which loads it only when `Enable-ZbxTelemetry` or the variable
`OTEL_EXPORTER_OTLP_ENDPOINT` turns export on. Contributors work on it; people who use the module never load it themselves.

- Using it: [Automation in PowerShell](../../docs/powershell/08-automation.md) exports the telemetry to a collector.
- Working on it: [why it loads in a context of its own](../../docs/adr/0028-module-load-context.md) and
  [the contributor contract](../../docs/design/powershell-module.md).

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
