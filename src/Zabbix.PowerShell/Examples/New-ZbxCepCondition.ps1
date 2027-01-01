# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Match events by name and by tag
# Each condition type compares a field of its own: EventName its -EventName, TagValue its -Tag and -TagValue.
New-ZbxCepCondition EventName Like -EventName 'Interface'
New-ZbxCepCondition TagValue Equal -Tag 'env' -TagValue 'prod'
#endregion
