# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Mark what a proxy receives with its site
# One attribute for each kind of signal; they go to New-ZbxProxyApm -AdditionalResourceAttribute.
'Traces', 'Metrics', 'Logs' | ForEach-Object { New-ZbxProxyApmAttribute 'site' 'dmz' -SignalType $_ }
#endregion
