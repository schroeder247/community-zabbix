# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Keep a maintenance to the problems with a name
# Only problems whose name contains the text are held back (Zabbix 8.0 and later); goes to New-ZbxMaintenance -EventName.
New-ZbxMaintenanceEventName 'Interface' -Operator Like
#endregion
