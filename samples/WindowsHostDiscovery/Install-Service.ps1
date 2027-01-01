# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Installs the WindowsHostDiscovery beside this script as a Windows service, or removes it.
.DESCRIPTION
    The service runs as its own virtual account, NT SERVICE\WindowsHostDiscovery: Windows creates it, it has no password and no
    rights but a service's, and it reaches the domain as this computer's account. The script doesn't start the service, because
    it needs a token first. Publish the program to a folder that only administrators can write to, such as one in Program Files.
.PARAMETER Uninstall
    Stops and removes the service, its event source, and its folder with the token.
.EXAMPLE
    .\Install-Service.ps1
.EXAMPLE
    .\Install-Service.ps1 -Uninstall
#>
[CmdletBinding()]
param([switch] $Uninstall)

$ErrorActionPreference = 'Stop'
$name = 'WindowsHostDiscovery'
$program = Join-Path $PSScriptRoot "$name.exe"
$data = Join-Path $env:ProgramData $name

function Invoke-Native([string] $Command, [string[]] $Arguments) {
    $output = & $Command @Arguments
    if ($LASTEXITCODE) { throw "$Command $($Arguments -join ' ') failed with ${LASTEXITCODE}: $output" }
}

if ($Uninstall) {
    if (Get-Service $name -ErrorAction SilentlyContinue) {
        Stop-Service $name
        Invoke-Native sc.exe 'delete', $name
    }
    if ([System.Diagnostics.EventLog]::SourceExists($name)) { [System.Diagnostics.EventLog]::DeleteEventSource($name) }
    if (Test-Path $data) { Remove-Item $data -Recurse }
    "Removed $name."
    return
}

if (-not (Test-Path $program)) { throw "$program doesn't exist. Run this script from the folder the program was published to." }

# The account exists once the service does.
New-Service -Name $name -BinaryPathName "`"$program`"" -DisplayName 'Zabbix host discovery' -StartupType Automatic `
    -Description "Keeps Zabbix's hosts in step with Active Directory's computers." | Out-Null
Invoke-Native sc.exe 'config', $name, 'obj=', "NT SERVICE\$name", 'start=', 'delayed-auto'
# A crash: start again after a minute, and forget earlier crashes after a day.
Invoke-Native sc.exe 'failure', $name, 'reset=', '86400', 'actions=', 'restart/60000/restart/60000/restart/60000'

# The token's folder: the system and the administrators write, the service reads, and nobody else opens it.
New-Item $data -ItemType Directory -Force | Out-Null
Invoke-Native icacls.exe $data, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', "NT SERVICE\${name}:(OI)(CI)R"

# Only an administrator can register an event source, so the service can't do it itself.
if (-not [System.Diagnostics.EventLog]::SourceExists($name)) { [System.Diagnostics.EventLog]::CreateEventSource($name, 'Application') }

"Installed $name. Next, give it a token, then start it:"
"  Read-Host -MaskInput 'API token' | & '$program' --set-token"
"  Start-Service $name"
