# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
using namespace System.Management.Automation

function Get-Sample($Parameter, [type] $Type) {
    $attr = $Parameter.Attributes
    $names = @($attr | ForEach-Object { $_.GetType().Name })
    if ('ZabbixSecretMacroAttribute' -in $names) { return '{$EXAMPLE}' }
    if ('ZabbixAllowedPskAttribute' -in $names) { return @{ audit = [securestring]::new() } }
    if ($Parameter.Name -in 'OfflineBuffer','MemoryBufferAge') { return [TimeSpan]::FromHours(1) }
    if ($Type -eq [Diagnostics.ActivityTraceId]) { return '0123456789abcdef0123456789abcdef' }
    $set = $attr.Where({ $_ -is [ValidateSetAttribute] })
    if ($set.Count) { return $set[0].ValidValues[0] }
    if ($Type.IsEnum) { return [enum]::GetNames($Type)[0] }
    if ($Type -eq [switch] -or $Type -eq [bool]) { return $true }
    if ($Type -eq [PSCredential]) { return [PSCredential]::new('fixture', [securestring]::new()) }
    if ($Type -eq [securestring]) { return [securestring]::new() }
    if ($Type -eq [scriptblock]) { return { 'example' } }
    if ($Type -eq [TimeSpan]) { return [TimeSpan]::FromSeconds(60) }
    if ($Type -eq [datetimeoffset]) { return [DateTimeOffset]::UnixEpoch }
    if ($Type -eq [TimeOnly]) { return [TimeOnly]::new(9,0) }
    if ($Type -eq [DateOnly]) { return [DateOnly]::new(2025,1,1) }
    if ($Type -eq [version]) { return [version]'7.4.0' }
    if ($Type -eq [uri]) { return [uri]'https://example.invalid/' }
    if ($Type -eq [Net.DnsEndPoint]) { return 'localhost:10051' }
    if ($Type -eq [Net.IPAddress]) { return '127.0.0.1' }
    if ($Type -eq [Text.Json.JsonElement]) { return [Text.Json.JsonElement]::Parse('{}') }
    if ($Type -in [int],[long],[ulong],[double]) {
        $range = $attr.Where({ $_ -is [ValidateRangeAttribute] })
        if ($range.Count -and $null -ne $range[0].MinRange -and $range[0].MinRange -gt 1) {
            return $range[0].MinRange
        }
        return 1
    }
    if ($Type -eq [hashtable] -or $Type -eq [Collections.IDictionary]) { return @{ env = 'test' } }
    if ($names -match '^ZabbixHexIdAttribute') { return '0123456789abcdef' }
    if ($names -match '^ZabbixTagConditionAttribute') { return 'env' }
    if ($names -match '^ZabbixNameValueListAttribute') { return @{ env = 'test' } }
    if ($Type -eq [string] -or $Type -eq [object] -or $Type -eq [psobject]) { return 'example' }
    if ($Type.Name -like 'ZabbixReference*' -or $Type.GetInterface('IZabbixId')) { return '42' }
    switch ($Type.Name) {
        'ZabbixApiMethod' { return 'host.get' }
        'ZabbixPeer' { return '127.0.0.1' }
        'ZabbixPort' { return 10050 }
        'ZabbixItemKey' { return 'agent.ping' }
        'ZabbixLldMacroName' { return '{#NAME}' }
        'ZabbixMacroName' { return '{$NAME}' }
        'ZabbixColor' { return '336699' }
        'ZabbixInterval' { return '30s' }
        'ZabbixDuration' { return '1m' }
        'ZabbixTimePeriod' { return '1-5,09:00-17:00' }
    }
    if ($Type.Namespace -eq 'Community.Zabbix.Requests') { return [Activator]::CreateInstance($Type) }
    if ($Type.Name -eq 'ZabbixConnection') { return $script:sampleConnection }
    if ($Type.Name -in 'ZabbixAgentSession','IZabbixSession') { return $script:agent }
    if ($Type.Name -in 'ZabbixProxySession','ZabbixPassiveProxySession') { return $script:proxy }
    if ($Type.Name -eq 'ZabbixAgentHandlerBinding') { return [Activator]::CreateInstance($Type) }
    if ($Type.Name -like 'ZabbixProxy*') {
        $clock = [DateTimeOffset]::UnixEpoch
        switch ($Type.Name) {
            'ZabbixProxyAutoregistrationItem' { return $Type::new($clock,'example',[ipaddress]::Loopback,'localhost',10050) }
            'ZabbixProxyAvailabilityItem' { return $Type::new([uint64]1, $null) }
            'ZabbixProxyConfiguration' { return $Type::Empty }
            'ZabbixProxyDataPage' { return $Type::new() }
            'ZabbixProxyHistoryItem' { return $Type::new(1,[uint64]42,$clock,'sample') }
            'ZabbixProxyDiscoveryItem' { return $Type::new($clock,[uint64]1,[uint64]2,[ipaddress]::Loopback,'localhost',10050,'example',0) }
            'ZabbixProxyTask' { return $Type::new('Data',$clock,[TimeSpan]::Zero) }
            'ZabbixProxyTaskResult' { return $Type::new('DataResult',$clock,[TimeSpan]::Zero,0,'example',[uint64]1) }
        }
    }
    return $null
}
