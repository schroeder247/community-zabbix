# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Imports a configuration document into the server.
.DESCRIPTION
The Import-ZbxConfiguration cmdlet applies a configuration document (text, or files with -Path, which takes wildcards, or -LiteralPath) in JSON, XML
or YAML (-Format, else a file's extension, else the text's first character) with configuration.import, creating or changing the hosts, templates, groups, maps,
media types and other objects it holds. -Rules says, for each kind of object, whether the import creates what is
missing, updates what exists and deletes what the document leaves out; without -Rules it creates and updates and
deletes nothing. Use -WhatIf to preview the operation or Compare-ZbxConfiguration to inspect the changes.
Import-ZbxConfiguration asks for confirmation only with -Confirm or a $ConfirmPreference of Medium or lower, and once
more when a rule deletes what the document leaves out (DeleteMissing), unless -Confirm:$false or -Force is given. A
document whose secrets were redacted, as Export-ZbxConfiguration writes them without -Unredacted, is refused rather than
written over the real passwords, unless -AllowRedacted is given.
#>
$null = Set-ZbxHost 'web-01' -Description 'Front end'

#region Restore a deleted template from an export
# -Rules (New-ZbxImportRule) says what the import may do to each kind of object.
# With no DeleteMissing rule, the import asks nothing at the default $ConfirmPreference.
$backup = Export-ZbxConfiguration -Template 'Web App' -Format Yaml
Remove-ZbxTemplate -Name 'Web App' -Confirm:$false
$backup | Import-ZbxConfiguration -Format Yaml -Rules (New-ZbxImportRule -CreateMissing Templates, Items) | Out-Null
Get-ZbxTemplate -Name 'Web App' | Select-Object TemplateId, HostName
#endregion

#region Put a host back the way a file describes it
# -Path reads the document from a file, in the format its extension names (.yaml here, as Export-ZbxConfiguration
# wrote it). UpdateExisting overwrites the host's current settings with the file's. -Unredacted keeps the host's
# passwords in the file, so the import puts them back too; a redacted file would be refused.
$path = Join-Path ([IO.Path]::GetTempPath()) 'web-01.yaml'
Export-ZbxConfiguration -Host 'web-01' -Path $path -Unredacted
Set-ZbxHost 'web-01' -Description 'changed by hand' | Out-Null
Import-ZbxConfiguration -Path $path -Rules (New-ZbxImportRule -UpdateExisting Hosts) | Out-Null
Get-ZbxHost -Name 'web-01' | Select-Object HostName, Description
Remove-Item $path
#endregion

#region Import a document with the default rules
# Without -Rules the import creates what is missing and updates what exists, for every kind of object, and deletes
# nothing: the SDK's ZabbixConfigurationImportRuleRequest.CreateAndUpdate.
Export-ZbxConfiguration -Host 'web-01' -Unredacted | Import-ZbxConfiguration | Out-Null
#endregion

#region Preview an import
# -WhatIf names the document without sending it; Compare-ZbxConfiguration shows what would change.
Export-ZbxConfiguration -Host 'web-01' | Import-ZbxConfiguration -Rules (New-ZbxImportRule -UpdateExisting Hosts) -WhatIf
#endregion
