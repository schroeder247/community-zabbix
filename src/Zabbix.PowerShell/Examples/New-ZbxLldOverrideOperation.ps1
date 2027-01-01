# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Change the items a rule makes
# Items whose prototype's name contains 'inode' are polled hourly and kept for a week.
New-ZbxLldOverrideOperation ItemPrototype 'inode' -Operator Like -Delay '1h' -History '7d' -Tag (New-ZbxTag 'scope' 'capacity')
#endregion

#region Leave triggers out
# Without a name to compare, the operation applies to every prototype of the kind.
New-ZbxLldOverrideOperation TriggerPrototype -Discover NoDiscover
#endregion
