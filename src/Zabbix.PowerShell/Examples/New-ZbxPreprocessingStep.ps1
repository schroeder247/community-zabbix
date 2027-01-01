# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Read one field of a JSON document
# The steps run in the order given. -Parameters is the step's own argument, here the JSONPath.
$steps = @(
    New-ZbxPreprocessingStep JsonPath '$.requests.total'
    New-ZbxPreprocessingStep DeltaSpeed
)
New-ZbxItem -Host 'web-01' -Name 'Request rate' -Key 'app.request.rate' -Type Trapper -ValueType Float -Preprocessing $steps |
    Select-Object Name, Key
#endregion

#region Store a value of your own when a step fails
# Without an error handler, the item becomes unsupported when the pattern does not match.
New-ZbxPreprocessingStep RegexSubstitution "version ([0-9.]+)`n\1" -ErrorHandler SetValue -ErrorHandlerParameters 'unknown'
#endregion

#region Give one item the steps of another
# A step read from the server binds every field, so each one is built again as it is.
$steps = (Get-ZbxItem -Host 'web-01' -Name 'Request rate' -Include Preprocessing).Preprocessing | New-ZbxPreprocessingStep
New-ZbxItem -Host 'db-01' -Name 'Query rate' -Key 'db.query.rate' -Type Trapper -ValueType Float -Preprocessing $steps |
    Select-Object Name, Key
#endregion
