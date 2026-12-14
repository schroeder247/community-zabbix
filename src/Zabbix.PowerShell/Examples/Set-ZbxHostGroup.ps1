# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Rename a host group
# -Name (position 0) is the group and -NewName its new name; hosts, permissions and actions follow.
Set-ZbxHostGroup 'Web servers' -NewName 'Web servers (production)' -PassThru | Select-Object GroupId, Name
#endregion

#region Preview renaming a group
# -WhatIf names the group the command would change, and changes nothing.
Set-ZbxHostGroup -Name 'Linux servers' -NewName 'Linux servers (production)' -WhatIf
#endregion
