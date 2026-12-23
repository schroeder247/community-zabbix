# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Collect events for five minutes, host by host
# The window goes to New-ZbxCepRule -Window (Zabbix 8.0 and later): each host's events are collected on their own.
New-ZbxCepWindow -Duration '5m' -GroupByHost
#endregion
