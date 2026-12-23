# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Stops exporting the module's telemetry for the connections and sessions opened from now on.
.DESCRIPTION
The Disable-ZbxTelemetry cmdlet turns off an export that Enable-ZbxTelemetry, or OTEL_EXPORTER_OTLP_ENDPOINT at load,
turned on. The connections and sessions that export go on exporting until they close, and the last one out flushes and
unloads the exporters.
#>
#region Stop exporting, and close the connection that still exports
# Disconnect-ZbxServer flushes what the connection recorded before it returns.
Disable-ZbxTelemetry
Disconnect-ZbxServer
(Get-ZbxTelemetry).Exporting
#endregion
