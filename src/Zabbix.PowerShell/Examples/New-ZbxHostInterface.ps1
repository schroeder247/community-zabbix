# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Add a second agent interface to a host
# -Host takes the host's name, id or object; -Main 0 makes it an additional interface of its type (each type has one
# main interface). The API requires -Dns even when the interface connects by IP, so pass '' for an IP-only interface.
New-ZbxHostInterface -Host 'web-01' -Type Agent -IP '10.0.0.21' -Dns '' -Port '10050' -UseIP IP -Main 0 |
    Select-Object InterfaceId, Type, IP, Port, Main
#endregion

#region Add a JMX interface reached by DNS name, through the pipeline
# A piped host binds -Host by its HostId property. -UseIP Dns connects by -Dns, so -IP may be empty.
Get-ZbxHost -Name 'db-01' | New-ZbxHostInterface -Type Jmx -Dns 'db-01.example.com' -IP '' -Port '12345' -UseIP Dns -Main 1 |
    Select-Object InterfaceId, Type, Dns, Port
#endregion

#region Add an SNMPv2 interface
# An SNMP interface also needs its SNMP details (version, community); there is no parameter per detail, so
# -AdditionalProperty passes the API's details object as it is documented.
New-ZbxHostInterface -Host 'db-01' -Type Snmp -IP '127.0.0.2' -Dns '' -Port '161' -UseIP IP -Main 1 `
    -AdditionalProperty @{ details = @{ version = 2; community = '{$SNMP_COMMUNITY}' } } |
    Select-Object InterfaceId, Type, IP, Port, @{ n = 'Community'; e = { $_.Details.Community } }
#endregion
