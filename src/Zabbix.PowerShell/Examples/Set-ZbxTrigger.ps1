# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Raise a trigger's severity
# -Name (position 0) takes the trigger's name, -Id its id, and the pipeline the trigger object.
Set-ZbxTrigger -Name 'Too many requests on web-01' -Severity Disaster
#endregion

#region Change the triggers of a host through the pipeline
# Get-ZbxTrigger writes the triggers and the command changes them in one call; -PassThru writes them back.
Get-ZbxTrigger -Host 'web-01' | Set-ZbxTrigger -Description 'Runbook: https://wiki.example.com/web' -PassThru |
    Select-Object Name, Description
#endregion

#region Disable a trigger without deleting it
# A disabled trigger raises no problems until it is enabled again with -Status Enabled.
Set-ZbxTrigger -Name 'Too many requests on web-01' -Status Disabled -PassThru | Select-Object Description, Status
#endregion
