# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Gets where the module exports its logs, spans and metrics over OTLP.
.DESCRIPTION
The Get-ZbxTelemetry cmdlet shows the export setting for the connections and sessions opened from now on: whether it is
on, the endpoint, the protocol, the service name, the names of the headers, and whether Enable-ZbxTelemetry or the
environment decided it. Exporting counts the connections and sessions that export now.
#>
#region Show the export setting
# A module imported with OTEL_EXPORTER_OTLP_ENDPOINT set shows Environment as the source.
Get-ZbxTelemetry
#endregion
