# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Ethernet interfaces

#region Create a global regular expression from two parts
# A name matches when every part holds: it is an Ethernet interface, and not a virtual one.
$parts = @(
    New-ZbxRegularExpressionPart MatchesRegex '^(eth|en)' -CaseSensitive
    New-ZbxRegularExpressionPart NotMatchesRegex '^veth'
)
New-ZbxRegularExpression -Name 'Ethernet interfaces' -Expression $parts | Select-Object Name
#endregion
