# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Exports the module's logs, spans and metrics to an OpenTelemetry collector over OTLP.
.DESCRIPTION
The Enable-ZbxTelemetry cmdlet turns on OTLP export for the connections and sessions opened after it, and the commands
that run without a connection. The OpenTelemetry SDK loads at the first one that exports, in a load context of the
module's own. The exporters serve the whole process, so another endpoint is refused while connections or sessions still
export. What a parameter leaves out, the OTEL_* environment variables give.
#>
#region Export to a local collector over gRPC
# The connections opened after the command export; Get-ZbxContext shows that the new one does.
Enable-ZbxTelemetry -Endpoint 'http://localhost:4317' -ServiceName 'zabbix-scripts'
Connect-ZbxServer -Uri 'https://zabbix.example/api_jsonrpc.php' -ApiToken $token
(Get-ZbxContext).Current.ExportsTelemetry
#endregion

# The exporters serve the whole process, so the connection that exports to the first collector is closed first.
Disconnect-ZbxServer

#region Export to a hosted collector over HTTP with an API key
# The key travels as a header on every export request; Get-ZbxTelemetry shows the header's name, never its value.
Enable-ZbxTelemetry -Endpoint 'https://otlp.example:4318' -Protocol HttpProtobuf -Headers @{ 'api-key' = $key } -PassThru
#endregion

# The export is turned off again: the setting is the process's, and a connection opened later would export too.
Disable-ZbxTelemetry
