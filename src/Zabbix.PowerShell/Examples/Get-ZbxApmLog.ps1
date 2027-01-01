# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Gets the log records of an application.
.DESCRIPTION
The Get-ZbxApmLog cmdlet reads log records with apmlog.get. It reads the last hour, or a trace named by its id whenever it was, unless -From and -Till say
otherwise, oldest first, at most -First records. It needs a connection made with Connect-ZbxServer to a Zabbix 8.0 server that stores
application data.
#>
#region Get the errors of a service
# OpenTelemetry numbers errors 17 to 20 and fatal errors 21 to 24.
Get-ZbxApmLog -ServiceName 'checkout' -SeverityNumber (17..24) | Select-Object Timestamp, SeverityText, Body
#endregion

#region Get what was logged during a request
# A piped trace gives its trace id.
Get-ZbxApmTrace -ServiceName 'checkout' -First 1 | Get-ZbxApmLog
#endregion
