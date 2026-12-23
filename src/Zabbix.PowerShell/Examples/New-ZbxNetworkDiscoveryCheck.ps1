# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Build an ICMP ping check
# The builder writes one check as a hashtable in the form New-ZbxNetworkDiscoveryRule -Check takes; nothing is sent until a discovery
# rule is created or changed with it.
New-ZbxNetworkDiscoveryCheck -Type Icmp
#endregion

#region Build an agent check that identifies the device
# -CheckKey is the item key the agent answers; -Unique makes this check's value decide whether two discovered devices
# are the same host (uniq). -Ports is the agent's port, or a list or range of ports.
New-ZbxNetworkDiscoveryCheck -Type ZabbixAgent -CheckKey 'system.hostname' -Ports 10050 -Unique
#endregion

#region Build an SNMPv2c check and a TCP port check
# An SNMP check's -CheckKey is the OID it reads. Its community is not part of it, as no secret is: New-ZbxNetworkDiscoveryRule
# and Set-ZbxNetworkDiscoveryRule take it as -SnmpCommunity, a SecureString. -Ports on a TCP check lists the ports to probe.
New-ZbxNetworkDiscoveryCheck -Type SnmpV2c -CheckKey '1.3.6.1.2.1.1.5.0' -Ports 161
New-ZbxNetworkDiscoveryCheck -Type Tcp -Ports '22,80,443'
#endregion

#region Build an SNMPv3 check
# The check names the SNMPv3 user, its security level and its protocols. Its passphrases are not part of it, so the
# hashtable never holds them: New-ZbxNetworkDiscoveryRule and Set-ZbxNetworkDiscoveryRule take them as SecureStrings.
New-ZbxNetworkDiscoveryCheck -Type SnmpV3 -CheckKey '1.3.6.1.2.1.1.5.0' -Ports 161 -Snmpv3SecurityName 'monitor' `
    -Snmpv3SecurityLevel AuthenticationAndPrivacy -Snmpv3AuthenticationProtocol Sha256 -Snmpv3PrivacyProtocol Aes128
#endregion

#region Create a discovery rule from the checks
# New-ZbxNetworkDiscoveryRule -Check binds the hashtables directly, alone or in an array. The rule is created
# disabled here, so the server does not scan the range yet.
$checks = @(
    New-ZbxNetworkDiscoveryCheck -Type Icmp
    New-ZbxNetworkDiscoveryCheck -Type ZabbixAgent -CheckKey 'system.hostname' -Ports 10050 -Unique
)
New-ZbxNetworkDiscoveryRule -Name 'Branch network' -IPRange '192.0.2.1-254' -Check $checks -Status Disabled | Out-Null
Get-ZbxNetworkDiscoveryRule -Name 'Branch network' -Include NetworkDiscoveryChecks |
    ForEach-Object Checks | Select-Object Type, Key, Ports, Unique
#endregion
