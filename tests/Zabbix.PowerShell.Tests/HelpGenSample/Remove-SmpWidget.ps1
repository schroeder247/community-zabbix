# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Removes widgets from the store.
.DESCRIPTION
The Remove-SmpWidget cmdlet deletes the widget given to -InputObject.
It asks first unless -Force is given.
#>
# The widget the first example removes.
$widget = Get-SmpWidget -Name 'gear'

#region Remove a widget
# The widget comes from the pipeline; -Force skips the prompt.
#
# A bare comment line starts a second paragraph.
$widget | Remove-SmpWidget -Force
#endregion

$spare = New-SmpWidget -Name 'spare'

#region Remove widgets in batches
# -BatchSize adds -ThrottleLimit.
$spare | Remove-SmpWidget -BatchSize 10 -ThrottleLimit 2
#endregion

Remove-SmpWidget -Name 'gear*' -Force
