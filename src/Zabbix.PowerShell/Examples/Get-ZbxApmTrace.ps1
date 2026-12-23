# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Gets the traces of an application.
.DESCRIPTION
The Get-ZbxApmTrace cmdlet reads traces with apmtrace.get: each is a request the application served, with its root
span. It reads the last hour, or a trace named by its id whenever it was, unless -From and -Till say
otherwise, oldest first, at most -First records. It needs a connection made with Connect-ZbxServer to a Zabbix 8.0 server that stores
application data.
#>
#region Get the slow requests of a service
# -MinDuration takes a time span or a time suffix.
Get-ZbxApmTrace -ServiceName 'checkout' -MinDuration '2s' | Select-Object Timestamp, SpanName, Duration, SpanCount, ErrorCount
#endregion

#region Get what happened in the slowest request
# A piped trace gives its trace id.
Get-ZbxApmTrace -ServiceName 'checkout' | Sort-Object Duration -Descending | Select-Object -First 1 | Get-ZbxApmSpan
#endregion
