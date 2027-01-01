# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Limit a user group to the application data of one service
# The filter goes to New-ZbxUserGroup or Set-ZbxUserGroup -ApmFilter (Zabbix 8.0 and later): the group's users see
# only the traces, metrics and logs whose attribute has the value.
New-ZbxApmFilter 'service.name' 'checkout' -SignalType All
#endregion
