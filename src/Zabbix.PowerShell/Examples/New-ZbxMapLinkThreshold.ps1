# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Color a link by an item's value
# From each threshold up, the link takes the threshold's color (Zabbix 7.4 and later).
New-ZbxMapLinkThreshold '10M' -Color Orange
New-ZbxMapLinkThreshold '100M' -Color Red -DrawType BoldLine
#endregion
