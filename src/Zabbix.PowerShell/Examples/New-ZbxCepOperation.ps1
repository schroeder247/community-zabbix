# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Tag the events a rule matches
# Operations run in the order of their -Position, each when what -ExecuteWhen names happens.
New-ZbxCepOperation -Position 1 -ExecuteWhen EventOccurred -Type AddTag -Tag 'correlated' -TagValue 'yes'
New-ZbxCepOperation -Position 2 -ExecuteWhen EventOccurred -Type IncreaseSeverity
#endregion
