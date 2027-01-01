# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Say where a host stands and who looks after it
# The inventory goes to -Inventory; only the fields given are changed.
$inventory = New-ZbxHostInventory -Location 'Rack 12' -Contact 'Shop team' -OS 'Debian 13'
Set-ZbxHost -Name 'web-01' -InventoryMode Manual -Inventory $inventory
(Get-ZbxHost -Name 'web-01' -Include Inventory).Inventory | Select-Object Location, Contact, OS
#endregion
