# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Create what is missing and change nothing else
# A kind no parameter names is left alone. All stands for every kind that has such a rule.
$rules = New-ZbxImportRule -CreateMissing All
Export-ZbxConfiguration -Template 'Web App' | Import-ZbxConfiguration -Rules $rules -WhatIf
#endregion

#region Make a template match its file
# The import also deletes the template's items and triggers the file no longer has.
New-ZbxImportRule -CreateMissing All -UpdateExisting All -DeleteMissing Items, Triggers
#endregion
