# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0

# Exercise the cleanup function without connecting to a server or running examples.
Describe 'Help example cleanup' {
    BeforeAll {
        $runner = Join-Path $PSScriptRoot '../../tools/Test-ZbxHelpExamples.ps1'
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($runner, [ref]$null, [ref]$null)
        $sweep = $ast.Find({
            param($node)
            $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Remove-Prefixed'
        }, $true)
        . ([scriptblock]::Create($sweep.Extent.Text))

        function Invoke-RpcBatch([object[]] $Calls) {
            foreach ($call in $Calls) {
                if ($call.Method -eq 'module.get') {
                    $call.Params.search.relative_path | Should -BeExactly "modules/$Prefix"
                    [pscustomobject]@{ result = @(
                        @{ moduleid = '21'; id = 'zbx-doc-ex-4-inventory-report'; relative_path = 'modules/zbx-doc-ex-4-inventory-report' }
                        @{ moduleid = '22'; id = 'zbx-doc-ex-4-inventory-report'; relative_path = 'widgets/map' }
                        @{ moduleid = '23'; id = 'other'; relative_path = 'modules/zbx-doc-ex-4-inventory-report' }
                        @{ moduleid = '24'; id = 'zbx-doc-ex-other'; relative_path = 'modules/zbx-doc-ex-other' }
                    ) }
                    continue
                }
                if ($call.Method -like '*.get') {
                    [pscustomobject]@{ result = @(
                        @{ name = 'zbx-doc-ex-sample'; id = '19' }
                        @{ name = 'other'; id = '20' }
                    ) }
                    continue
                }
                $sent.Add("$($call.Method) $($call.Params -join ',')")
                if ($call.Method -eq $reject -and $sent.Count -le $lastFailure) {
                    [pscustomobject]@{ error = @{ message = 'Application error.'; data = $reason } }
                }
                else { [pscustomobject]@{ result = @{} } }
            }
        }
    }

    BeforeEach {
        $Prefix = 'zbx-doc-ex-'
        $SweepTypes = @(@('maintenance', 'id', 'name'), @('host', 'id', 'name'))
        $sent = [Collections.Generic.List[string]]::new()
        $reject = 'maintenance.delete'
        $lastFailure = 2
        $reason = 'SQL statement execution has failed "DELETE FROM maintenances WHERE maintenanceid=19"'
    }

    It 'retries only the rolled back deletion and keeps the original id' {
        Remove-Prefixed
        ($sent -join ',') | Should -Be 'maintenance.delete 19,host.delete 19,maintenance.delete 19'
    }
    It 'surfaces a second SQL failure' {
        $lastFailure = 3
        { Remove-Prefixed } | Should -Throw '*maintenance.delete*SQL statement*'
        $sent.Count | Should -Be 3
    }
    It 'does not retry an unrelated maintenance error' {
        $reason = 'No permissions.'
        { Remove-Prefixed } | Should -Throw '*maintenance.delete*No permissions*'
        $sent.Count | Should -Be 2
    }
    It 'deletes only the example module with the matching identifier and path' {
        $SweepTypes = ,@('module', 'moduleid', 'id')
        Remove-Prefixed
        ($sent -join ',') | Should -BeExactly 'module.delete 21'
    }
    It 'does not retry a different delete' {
        $reject = 'host.delete'
        { Remove-Prefixed } | Should -Throw '*host.delete*'
        $sent.Count | Should -Be 2
    }
}
