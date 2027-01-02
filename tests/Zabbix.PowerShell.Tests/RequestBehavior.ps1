# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Executed only by RequestBehaviorTests in its isolated test runspace.
$ErrorActionPreference = 'Stop'
$failures = [Collections.Generic.List[string]]::new()

function Get-FieldValue($p) {
    $type = $p.ParameterType
    if ($type.IsArray) { $type = $type.GetElementType() }
    $type = [Nullable]::GetUnderlyingType($type) ?? $type
    if ($p.Name -eq 'AdditionalProperty') { return @{ fixture = 'extra' } }
    if ($p.Name -in 'SortField','Include') {
        $line = "$name -$($p.Name) "
        $choices = @([CommandCompletion]::CompleteInput($line, $line.Length, $null).CompletionMatches.CompletionText)
        # Pagination already sorts by id. Prefer a different field.
        if ($p.Name -eq 'SortField') {
            $other = @($choices -notmatch 'Id$')
            if ($other.Count) { return $other[0] }
        }
        return @($choices)[-1]
    }
    if ($p.Name -eq 'SortOrder') { return 'Descending' }
    if ($p.Name -eq 'Filter' -and $cmd.Verb -eq 'Get') {
        if ($name -like 'Get-ZbxApm*') { return @{ time_from=1; time_till=10; limit=19 } }
        if ($name -eq 'Get-ZbxHostDashboard') { return @{ hostids=@('42'); limit=19 } }
        return @{ Limit = 19 }
    }
    switch ("$name/$($p.Name)") {
        'New-ZbxCorrelation/Filter' { return @{ evaltype=0; conditions=@() } }
        'New-ZbxHttpTest/Step' { return @{ name='home'; url='http://localhost/' } }
        'New-ZbxIconMap/Mapping' { return @{ iconid='42'; inventory_link=1; expression='example' } }
        'New-ZbxRegularExpression/Expression' { return @{ expression_type=0; expression='example' } }
        'New-ZbxValueMap/Mapping' { return @{ newvalue='example' } }
    }
    if ($type.Name -eq 'ZabbixItemType' -and $p.Name -eq 'Type') { return 'Trapper' }
    if ($type -eq [securestring]) { return [Net.NetworkCredential]::new('', 'fixture').SecurePassword }
    if ($type -eq [pscredential]) { return [pscredential]::new('example',[Net.NetworkCredential]::new('', 'fixture').SecurePassword) }
    Get-Sample $p $type
}

function Invoke-Fixture($values, $operation = $verb, $row = $null) {
    $queue = $requests
    if ([object]::ReferenceEquals($values.Connection, $legacy)) { $queue = $oldRequests }
    $queue.Clear()
    try {
        if ($null -ne $row) { $null = $row | & $cmd @values }
        else { $null = & $cmd @values }
        throw 'Missing API rejection'
    } catch {
        if ($_.FullyQualifiedErrorId -notlike 'ZabbixApi.*,*') { throw }
    }
    $calls = $queue.ToArray()
    if ($calls.Length -ne 1) { throw "Expected one request, saw $($calls.Length)" }
    $call = $calls[0]
    if ($call.Item1 -cne "$resource.$operation") { throw "Unexpected method $($call.Item1)" }
    $call.Item2.GetRawText()
}

$checked = $exercised = 0
foreach ($cmd in Get-Command -Module Community.Zabbix -CommandType Cmdlet) {
    if ($cmd.Verb -ne $family) { continue }
    $name = $cmd.Name
    $resource = switch ($cmd.Noun.Substring(3)) {
        'NetworkDiscoveryCheck' { 'dcheck' }
        'NetworkDiscoveryRule' { 'drule' }
        'DiscoveredHost' { 'dhost' }
        'DiscoveredService' { 'dservice' }
        'Setting' { 'settings' }
        'RegularExpression' { 'regexp' }
        default { $_.ToLowerInvariant() }
    }
    $base = $cmd.ImplementingType.BaseType.Name
    if ($base -notmatch '^Zabbix(Singleton)?(New|Get|Set|Remove)Cmdlet' -and $name -notlike 'Get-ZbxApm*') { continue }
    $checkpoint.Invoke("$name setup")
    $verb = @{ Get='get'; Set='update'; New='create'; Remove='delete' }[$cmd.Verb]
    $meta = [CommandMetadata]::new($cmd)
    $default = $cmd.ParameterSets.Where({ $_.IsDefault })[0]
    if (!$default) { $default = $cmd.ParameterSets[0] }
    $options = @{ Connection = $sampleConnection }
    if ($name -like '*-ZbxHostInterface' -and $verb -ne 'get') { $options.Connection = $legacy }
    foreach ($key in 'Force','PassThru','BatchSize','FailurePolicy') {
        if ($meta.Parameters.ContainsKey($key)) { $options[$key] = Get-FieldValue $meta.Parameters[$key] }
    }
    if ($options.BatchSize) { $options.ThrottleLimit = 2 }
    if ($cmd.Parameters.ContainsKey('Confirm')) { $options.Confirm = $false }
    if ($cmd.Verb -in 'Set','Remove' -and $meta.Parameters.Id) {
        $options.Id = Get-FieldValue $meta.Parameters.Id
    }
    foreach ($p in $default.Parameters.Where({ $_.IsMandatory })) {
        $options[$p.Name] = Get-FieldValue $meta.Parameters[$p.Name]
    }
    if ($cmd.Verb -eq 'New' -and $meta.Parameters.HostReference -and $meta.Parameters.Template) { $options.HostReference = '42' }
    if ($name -eq 'New-ZbxUserMacro') { $options.Macro = '{$NAME}'; $options.Value = 'fixture' }
    if ($cmd.Verb -in 'Set','Remove' -and $meta.Parameters.Name) {
        $checkpoint.Invoke("$name -Name")
        $byName = $options.Clone()
        $byName.Remove('Id')
        $byName.Name = Get-FieldValue $meta.Parameters.Name
        if ($cmd.Verb -eq 'Set') { $byName.AdditionalProperty = @{ fixture = 'extra' } }
        try {
            $lookup = Invoke-Fixture $byName 'get'
            if ($lookup -notmatch 'example|NAME|agent.ping') { throw 'Lookup omitted name' }
        }
        catch { $failures.Add("$name lookup $($_.FullyQualifiedErrorId.Split(',')[0]) $($_.Exception.Message)") }
    }
    $checkpoint.Invoke("$name baseline")
    try { $baseline = Invoke-Fixture $options }
    catch { $failures.Add("$name baseline $($_.FullyQualifiedErrorId.Split(',')[0]) $($_.Exception.Message)"); continue }
    $exercised++
    if ($name -in 'New-ZbxImage','New-ZbxModule','New-ZbxRole') {
        $column = if ($name -eq 'New-ZbxModule') { 'ModuleIdentifier' } else { 'Name' }
        $checkpoint.Invoke("$name pipeline")
        $byRow = $options.Clone()
        $row = [pscustomobject]@{ $column = $byRow[$column] }
        $byRow.Remove($column)
        try {
            if ((Invoke-Fixture $byRow $verb $row) -cne $baseline) { throw "Piped $column changed the request" }
        }
        catch { $failures.Add("$name pipeline $($_.Exception.Message)") }
    }
    if ($options.ContainsKey('Id') -and $baseline -notmatch '42') { $failures.Add("$name missing target id") }
    if ($options.ContainsKey('Confirm')) {
        $checkpoint.Invoke("$name -WhatIf")
        $requests.Clear()
        $oldRequests.Clear()
        try {
            if (@(& $cmd @options -WhatIf).Count -or $requests.Count -or $oldRequests.Count) {
                $failures.Add("$name -WhatIf sent a request or emitted success output")
            }
        }
        catch { $failures.Add("$name preview $($_.FullyQualifiedErrorId.Split(',')[0])") }
    }
    foreach ($p in $meta.Parameters.Values) {
        $key = $p.Name
        if ($options.ContainsKey($key) -or $key -in 'InputObject','Global','GlobalMacroId' -or
            ($cmd.Verb -in 'Set','Remove' -and $key -eq 'Name')) { continue }
        try {
            $checkpoint.Invoke("$name -$key ($checked fields checked)")
            $values = $options.Clone()
            if ($key -in 'ScriptParameters','ContentType','Right') { $values.Connection = $legacy }
            if ($key -in 'SnmpCommunity','Snmpv3AuthenticationPassphrase','Snmpv3PrivacyPassphrase') {
                $version = if ($key -eq 'SnmpCommunity') { 'SnmpV1' } else { 'SnmpV3' }
                $values.Check = New-ZbxNetworkDiscoveryCheck $version -CheckKey sysName.0
            }
            if ($key -eq 'Template' -and $values.HostReference) { $values.Remove('HostReference') }
            if ($key -eq 'SortOrder') { $values.SortField = Get-FieldValue $meta.Parameters.SortField }
            if ($name -eq 'Get-ZbxHistory' -and $key -in 'Source','Value') { $values.ValueType = 'Log' }
            $values[$key] = Get-FieldValue $p
            if ($key -eq 'Template' -and $options.HostReference) { $values.Template = '43' }
            $actual = Invoke-Fixture $values
            # These switches schedule a second call only after a successful write.
            # Token generation and template unlink have dedicated success tests.
            if ($key -in 'Generate','UnlinkTemplate') {
                if ($actual -cne $baseline) { throw 'Follow-up leaked into the first write' }
            }
            elseif ($key -eq 'SortField' -and $actual -ceq $baseline) {
                # Some objects have only the default sort key.
                $sort = ($actual | ConvertFrom-Json -AsHashtable).sortfield
                if (!$sort -or @($sort)[0] -ine $values.SortField) { throw "Missing sort $($values.SortField) ($sort)" }
            }
            elseif ($name -eq 'Get-ZbxItem' -and $key -in 'LastValue','PreviousValue') {
                # History is enriched after SQL selection. GetSelectionOptionsTests exercises the local match.
                if ($actual -cne $baseline) { throw 'A local condition leaked into the request' }
            }
            elseif ($actual -ceq $baseline) { throw 'Unchanged request' }
            if ($key -eq 'AdditionalProperty' -and $actual -notmatch '"fixture":"extra"') { throw 'Override not sent' }
            if ($key -eq 'SortOrder' -and $actual -notmatch '"DESC"') { throw 'Missing descending order' }
            $checked++
        }
        catch { $failures.Add("$name -$key $($_.FullyQualifiedErrorId.Split(',')[0]) $($_.Exception.Message)") }
    }
}
# Guard against silently losing an entire family or field when metadata changes.
$minimum = @{ New = 43,693; Set = 47,905; Get = 61,743; Remove = 43,0 }[$family]
if ($exercised -lt $minimum[0] -or $checked -lt $minimum[1]) {
    $failures.Add("$family coverage dropped to $exercised commands and $checked field checks")
}
$failures
