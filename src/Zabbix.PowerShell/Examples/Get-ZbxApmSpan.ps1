# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Gets the spans of an application's traces.
.DESCRIPTION
The Get-ZbxApmSpan cmdlet reads spans with apmspan.get: each is one timed operation of a trace. It reads the last hour, or a trace named by its id whenever it was, unless -From and -Till say
otherwise, oldest first, at most -First records. It needs a connection made with Connect-ZbxServer to a Zabbix 8.0 server that stores
application data.
#>
#region Get the spans of one operation
# A span's name is matched exactly.
Get-ZbxApmSpan -ServiceName 'checkout' -SpanName 'SELECT orders' -First 20 | Select-Object Timestamp, Duration, StatusCode
#endregion

#region Get the spans of a day by an attribute
# -Filter is the whole selection, so it names its window.
Get-ZbxApmSpan -Filter @{
    TimeFrom       = (Get-Date).AddDays(-1)
    TimeTo         = Get-Date
    SpanAttributes = @(@{ Key = 'http.response.status_code'; Operator = 'Equal'; Value = '500' })
}
#endregion
