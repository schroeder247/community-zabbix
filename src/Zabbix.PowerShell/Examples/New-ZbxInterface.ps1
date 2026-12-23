# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Create a host with two interfaces
# The agent interface is found by its address, the SNMP interface by its name in DNS.
$interfaces = @(
    New-ZbxInterface Agent -IP '10.0.0.12' -Port 10050 -UseIP IP -Main Primary
    New-ZbxInterface Snmp -Dns 'web-02.example.com' -Port 161 -UseIP Dns -Main Primary -Details (New-ZbxSnmpDetail -Version V2c -Community '{$SNMP_COMMUNITY}')
)
New-ZbxHost -Name 'web-02' -Group 'Web servers' -Interface $interfaces | Out-Null
Get-ZbxHostInterface -Host 'web-02' | Select-Object Type, IP, Dns, Port
#endregion
