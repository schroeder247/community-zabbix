# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Run in a fresh process against the repository's disposable lab only.
# Creates a disabled web scenario and two unmonitored hosts per server, deleting them by returned id.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $LabState,
    [ValidateSet('7.0', '7.4', '8.0')][string[]] $Server = @('7.0', '7.4', '8.0'),
    [ValidateSet('Debug', 'Release')][string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot/../../src/Zabbix.PowerShell/bin/$Configuration/net10.0/Community.Zabbix.psd1"
$command = Get-Command Get-ZbxHost
if (!$command.Parameters.ContainsKey('Include') -or $command.Parameters.ContainsKey('Select')) {
    throw 'Unexpected host selection parameters'
}

$ports = @{ '7.0' = 18070; '7.4' = 18074; '8.0' = 18080 }
foreach ($label in $Server) {
    $port = $ports[$label]
    $token = [System.Security.SecureString]::new()
    $connection = $null
    try {
        foreach ($character in (Get-Content -Raw "$LabState/token-$port").Trim().ToCharArray()) {
            $token.AppendChar($character)
        }
        $token.MakeReadOnly()
        $connection = Connect-ZbxServer -Uri "http://localhost:$port/api_jsonrpc.php" -ApiToken $token -PassThru
        $version = Invoke-ZbxApi apiinfo.version
        if ($version -notlike "$label.*") { throw "Wrong lab for $label" }
        $record = Get-ZbxHost -Name 'Zabbix server'
        $id = $record.HostId
        if (!$id) { throw 'Missing lab host' }
        foreach ($value in @($id, $id.Value, "$id", [pscustomobject]@{ HostId = "$id" })) {
            $found = @($value | Get-ZbxHost)
            if ($found.Count -ne 1 -or $found[0].HostId -ne $id) {
                throw "Piped $($value.GetType().Name) did not select host $id"
            }
        }

        $prefix = 'zbx-it-check-' + [guid]::NewGuid().ToString('N')
        $created = Invoke-ZbxApi httptest.create @{
            hostid = "$id"
            name = "$prefix-probe"
            status = 1
            steps = @(@{ name = 'disabled'; url = 'http://localhost/'; no = 1 })
        } -Confirm:$false
        $scenario = $created.httptestids[0]
        if (!$scenario) { throw 'Missing scenario id' }
        try {
            $counts = foreach ($wild in $false, $true) {
                $rows = @(Invoke-ZbxApi httptest.get @{
                    output = @('httptestid')
                    search = @{ name = "$prefix-*" }
                    searchWildcardsEnabled = $wild
                })
                @($rows | Where-Object httptestid -EQ $scenario).Count
            }
            "$($PSVersionTable.PSVersion) / $version   host inputs 4/4   wildcard off/on $($counts -join '/')"
            if (($counts -join '/') -ne '0/1') { throw "Unexpected search results for $version" }
        }
        finally {
            $null = Invoke-ZbxApi httptest.delete -Body @("$scenario") -Confirm:$false
        }

        # The visible-name search is a negative control for the README's technical-name wildcard.
        $group = (Get-ZbxHostGroup -Name 'Linux servers').GroupId
        if (!$group) { throw 'Missing lab group' }
        $newIds = @()
        try {
            foreach ($pair in @(
                @{ host = "web-$prefix"; name = "Team $prefix" }
                @{ host = "db-$prefix"; name = "Team web $prefix" }
            )) {
                $created = Invoke-ZbxApi host.create @{
                    host = $pair.host
                    name = $pair.name
                    status = 1
                    groups = @(@{ groupid = "$group" })
                } -Confirm:$false
                $newIds += "$($created.hostids[0])"
            }
            $byName = @(Get-ZbxHost -Name 'web-*' | Where-Object { "$($_.HostId)" -in $newIds })
            $cancel = [Threading.CancellationToken]::None
            $q = [Community.Zabbix.Requests.ZabbixHostGetParameters]::new()
            $q.Search.VisibleName = 'web'
            $byVisible = @($connection.Client.Hosts.ListAsync($q, $cancel).GetAwaiter().GetResult() |
                Where-Object { "$($_.HostId)" -in $newIds })
            $q = [Community.Zabbix.Requests.ZabbixHostGetParameters]::new()
            $q.Search.HostName = 'web-*'
            $q.SearchWildcardsEnabled = $true
            $byTechnical = @($connection.Client.Hosts.ListAsync($q, $cancel).GetAwaiter().GetResult() |
                Where-Object { "$($_.HostId)" -in $newIds })
            if ($byName.Count -ne 1 -or "$($byName[0].HostId)" -ne $newIds[0] -or
                $byVisible.Count -ne 1 -or "$($byVisible[0].HostId)" -ne $newIds[1] -or
                $byTechnical.Count -ne 1 -or "$($byTechnical[0].HostId)" -ne $newIds[0]) {
                throw "Unexpected README selection on $version"
            }
            "$version   README technical wildcard matched PowerShell, visible-name control selected the other host"
        }
        finally {
            if ($newIds.Count) { $null = Invoke-ZbxApi host.delete -Body $newIds -Confirm:$false }
        }
    }
    finally {
        try { if ($connection) { Disconnect-ZbxServer -Connection $connection } }
        finally { $token.Dispose() }
    }
}
