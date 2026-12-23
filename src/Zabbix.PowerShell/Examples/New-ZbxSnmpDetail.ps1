# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Add an SNMPv2 interface to a host
# The community is given as the user macro that holds it, never as text: the macro's value can be a secret.
New-ZbxUserMacro -Host 'web-01' -Macro 'SNMP_COMMUNITY' -Type Secret -Value 'public' | Out-Null
$snmp = New-ZbxSnmpDetail -Version V2c -Community '{$SNMP_COMMUNITY}' -Bulk
New-ZbxHostInterface -Host 'web-01' -Type Snmp -IP '10.0.0.11' -Port 161 -UseIP IP -Main Primary -Details $snmp | Select-Object Type, IP, Port
#endregion

#region Describe an SNMPv3 user
# Both passphrases are macros too.
New-ZbxSnmpDetail -Version V3 -SecurityName 'monitor' -SecurityLevel AuthenticationAndPrivacy `
    -AuthenticationProtocol Sha256 -AuthenticationPassphrase '{$SNMP.AUTH}' -PrivacyProtocol Aes128 -PrivacyPassphrase '{$SNMP.PRIV}'
#endregion
