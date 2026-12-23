// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>Specifies what a <c>zabbix.stats</c> request asks a proxy for: its <c>type</c> (<c>zbxtrapper/trapper.c</c>'s stats family).</summary>
public enum ZabbixProxyStatisticsType
{
    /// <summary>The internal statistics, the values of the <c>zabbix[...]</c> internal items: a request without <c>type</c>, or with one other than <c>queue</c>.</summary>
    Internal = 0,

    /// <summary>How many items are overdue in the request's window: <c>"type":"queue"</c>.</summary>
    Queue = 1,
}
