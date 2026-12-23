# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#Requires -Version 7.6

<#
.SYNOPSIS
Asks a Zabbix server's database what the API has no command for, with the DatabaseExplorer sample's own EF Core model.

.DESCRIPTION
The script loads the program's assembly and calls the same queries as Program.cs. It returns objects, so sort, format or
export them, or pipe an item to a command of the module Community.Zabbix: each carries the ItemId the API knows it by.

Build the program first:

    dotnet build samples/DatabaseExplorer

To use the module Community.Zabbix in the same session, import it before you run the script.

.EXAMPLE
./Explore-ZabbixDatabase.ps1 -Report Busiest -Hours 24 -First 20 | Format-Table Values, HostName, Key, Delay

.EXAMPLE
./Explore-ZabbixDatabase.ps1 -StoreFile ./agent.db | Group-Object Key -NoElement
#>
[CmdletBinding(DefaultParameterSetName = 'Report')]
param(
    # Tables: the largest tables. Busiest: the items that stored the most values. Silent: the enabled items that stored
    # none. Noisiest: the triggers that started the most problems.
    [Parameter(Mandatory, ParameterSetName = 'Report', Position = 0)]
    [ValidateSet('Tables', 'Busiest', 'Silent', 'Noisiest')]
    [string] $Report,

    # How far back Busiest, Silent and Noisiest look.
    [Parameter(ParameterSetName = 'Report')]
    [ValidateRange('Positive')]
    [double] $Hours = 1,

    # The database's connection string, for Npgsql.
    [Parameter(ParameterSetName = 'Report')]
    [ValidateNotNullOrEmpty()]
    [string] $ConnectionString = $env:ZABBIX_DATABASE,

    # The SQLite file of an agent's or a proxy's store: returns the values that wait in it.
    [Parameter(Mandatory, ParameterSetName = 'Store')]
    [string] $StoreFile,

    # How many rows to return, from each store with -StoreFile. The database stops there too.
    [ValidateRange('Positive')]
    [int] $First = 10,

    # The folder the program was built to.
    [string] $ProgramFolder = (Join-Path $PSScriptRoot 'bin' 'Debug' 'net10.0')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$program = Join-Path $ProgramFolder 'DatabaseExplorer.dll'
if (-not (Test-Path $program)) {
    throw "There is no $program. Build the program first: dotnet build samples/DatabaseExplorer"
}

if (-not ('DatabaseExplorer.ZabbixDatabase' -as [type])) {
    # PowerShell finds the assemblies the program needs, EF Core and the providers among them, beside the one it loads.
    Add-Type -Path $program

    # It doesn't look for a native library where a build puts it, and SQLite is one.
    [System.Runtime.Loader.AssemblyLoadContext]::Default.add_ResolvingUnmanagedDll({
            param($assembly, $name)
            $folder = Join-Path $ProgramFolder 'runtimes' ([System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier) 'native'
            $library = if ($name -eq 'e_sqlite3') { Get-ChildItem $folder -Filter '*e_sqlite3.*' -ErrorAction Ignore | Select-Object -First 1 }
            if ($library) { [System.Runtime.InteropServices.NativeLibrary]::Load($library.FullName) } else { [IntPtr]::Zero }
        }.GetNewClosure())
}

# Take is added before the query runs, so it's part of the SQL; Select-Object -First would come after it. ToList runs the
# query and closes its reader: PowerShell leaves the reader open when it enumerates a query itself, and the context's next
# query then fails. A script block can't become a Where, so each question is a method of the program, written in C#.
if ($StoreFile) {
    $store = [DatabaseExplorer.StoreFile]::new((Convert-Path $StoreFile))
    try {
        foreach ($table in [System.Linq.Enumerable]::ToList($store.Tables())) {
            [System.Linq.Enumerable]::ToList([System.Linq.Queryable]::Take($store.Waiting($table), $First))
        }
    }
    finally { $store.Dispose() }
    return
}

$since = [DateTimeOffset]::UtcNow.AddHours(-$Hours)
$database = [DatabaseExplorer.ZabbixDatabase]::new($ConnectionString)
try {
    $query = switch ($Report) {
        # The comma keeps PowerShell from running the query here.
        'Tables' { , $database.TableSizes() }
        'Busiest' { , $database.BusiestItems($since) }
        'Silent' { , $database.SilentItems($since) }
        'Noisiest' { , $database.NoisiestTriggers($since) }
    }
    [System.Linq.Enumerable]::ToList([System.Linq.Queryable]::Take($query, $First))
}
finally { $database.Dispose() }
