# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Office printers; Office switches
#region Create a discovery rule that pings a range
# -IPRange takes ranges, CIDR blocks and lists; -Delay is how often the server scans (1h by default). The rule is
# created disabled so nothing is scanned yet; the created rule is read back and written.
New-ZbxNetworkDiscoveryRule -Name 'Branch network' -IPRange '192.0.2.1-254' -Delay '1h' -Status Disabled `
    -Check (New-ZbxNetworkDiscoveryCheck -Type Icmp) |
    Select-Object NetworkDiscoveryRuleId, Name, IPRange, Delay, Status
#endregion

Remove-ZbxNetworkDiscoveryRule -Name 'Branch network' -Confirm:$false

#region Create a rule with several checks
# Each check is one kind of probe; -Unique on one of them decides when two devices are the same host. -ConcurrencyMax
# limits how many checks run at once (0: unlimited).
$checks = @(
    New-ZbxNetworkDiscoveryCheck -Type Icmp
    New-ZbxNetworkDiscoveryCheck -Type ZabbixAgent -CheckKey 'system.hostname' -Ports 10050 -Unique
    New-ZbxNetworkDiscoveryCheck -Type Tcp -Ports '22,443'
)
New-ZbxNetworkDiscoveryRule -Name 'Branch network' -IPRange '192.0.2.0/24' -Check $checks -ConcurrencyMax 10 -Status Disabled |
    Out-Null
Get-ZbxNetworkDiscoveryRule -Name 'Branch network' -Include NetworkDiscoveryChecks |
    ForEach-Object Checks | Select-Object Type, Key, Ports, Unique
#endregion

#region Let a proxy run the discovery
# -Proxy takes the proxy's name, id or object: the proxy scans its own network and reports what it finds to the server.
# -SnmpCommunity is a SecureString, set on every SNMPv1 and SNMPv2c check of -Check that sets none of its own; a macro
# works as well as a literal.
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Active
$community = ConvertTo-SecureString '{$SNMP_COMMUNITY}' -AsPlainText -Force
New-ZbxNetworkDiscoveryRule -Name 'Office printers' -IPRange '192.0.2.100-120' -Proxy 'proxy-01' -Status Disabled `
    -Check (New-ZbxNetworkDiscoveryCheck -Type SnmpV2c -CheckKey '1.3.6.1.2.1.1.1.0' -Ports 161) -SnmpCommunity $community |
    Select-Object Name, IPRange, ProxyId
#endregion

#region Give the SNMPv3 checks their passphrases
# A check never holds a passphrase. -Snmpv3AuthenticationPassphrase and -Snmpv3PrivacyPassphrase take SecureStrings
# (Read-Host -AsSecureString reads one) and set them on every SNMPv3 check of -Check that sets none of its own, only
# when the request is built; given with no SNMPv3 check, they are refused (ZabbixSecretUnused).
$auth = ConvertTo-SecureString 'auth-passphrase' -AsPlainText -Force
$priv = ConvertTo-SecureString 'priv-passphrase' -AsPlainText -Force
$switch = New-ZbxNetworkDiscoveryCheck -Type SnmpV3 -CheckKey '1.3.6.1.2.1.1.5.0' -Ports 161 -Snmpv3SecurityName 'monitor' `
    -Snmpv3SecurityLevel AuthenticationAndPrivacy -Snmpv3AuthenticationProtocol Sha256 -Snmpv3PrivacyProtocol Aes128
New-ZbxNetworkDiscoveryRule -Name 'Office switches' -IPRange '192.0.2.200-220' -Check $switch -Status Disabled `
    -Snmpv3AuthenticationPassphrase $auth -Snmpv3PrivacyPassphrase $priv |
    Select-Object Name, IPRange, Status
#endregion
