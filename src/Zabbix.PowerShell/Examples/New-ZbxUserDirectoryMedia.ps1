# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Take a user's e-mail address from the directory
# The directory's attribute mail fills in the address of the user's Email media.
Get-ZbxMediaType -Name 'Email' | New-ZbxUserDirectoryMedia -Name 'Work e-mail' -Attribute 'mail' -Severity High, Disaster
#endregion
