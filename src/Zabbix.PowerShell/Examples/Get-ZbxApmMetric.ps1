# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Gets the metric points of an application.
.DESCRIPTION
The Get-ZbxApmMetric cmdlet reads metric points with apmmetric.get. It reads the last hour unless -From and -Till say otherwise, oldest first,
at most -First records. It needs a connection made with Connect-ZbxServer to a Zabbix 8.0 server that stores
application data.
#>
#region Get a metric of a service
# A metric's name is matched exactly.
Get-ZbxApmMetric 'process.cpu.time' -ServiceName 'checkout' | Select-Object TimeUnix, Value, MetricUnit
#endregion

#region List the metrics a service sends
# Every point carries its metric's name.
Get-ZbxApmMetric -ServiceName 'checkout' | Select-Object MetricName, Type -Unique
#endregion
