# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Let a proxy take application data
# The settings go to New-ZbxProxy or Set-ZbxProxy -Apm (Zabbix 8.0 and later); the attribute is added to all it receives.
New-ZbxProxyApm -DataCollectionEnabled -MaxMessagesPerSecond 1000 -AdditionalResourceAttribute (New-ZbxProxyApmAttribute 'site' 'dmz' -SignalType Traces)
#endregion
