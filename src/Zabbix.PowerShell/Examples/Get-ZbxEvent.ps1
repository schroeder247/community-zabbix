# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Get the last day's events of a host
# -Host takes a host's name, id or object; -From takes a date, Unix seconds or a clock.
Get-ZbxEvent -Host 'web-01' -From (Get-Date).AddDays(-1) | Select-Object EventId, Name, Severity, Clock
#endregion

#region Get the newest trigger events with their tags
# -SortField and -SortOrder sort on the server; -First keeps the first ten, and -Include Tags adds each event's tags.
Get-ZbxEvent -Group 'Linux servers' -SortField Clock -SortOrder Descending -First 10 -Include Tags |
    Select-Object Name, Severity, @{ n = 'Tags'; e = { ($_.Tags | ForEach-Object { '{0}={1}' -f $_.Tag, $_.Value }) -join ', ' } }
#endregion

#region Find the events with a name
# A * in -Name searches instead of matching exactly.
Get-ZbxEvent -Name 'Too many requests*' -First 5 | Select-Object EventId, Name, Clock
#endregion
