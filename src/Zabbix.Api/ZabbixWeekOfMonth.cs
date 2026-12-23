// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>Specifies the week of a month whose days a monthly maintenance period starts on.</summary>
/// <remarks>Zabbix counts a weekday's occurrences: the second week's Tuesday is the month's second Tuesday.</remarks>
public enum ZabbixWeekOfMonth
{
    /// <summary>The first (1 on the wire).</summary>
    First = 0,

    /// <summary>The second (2 on the wire).</summary>
    Second = 1,

    /// <summary>The third (3 on the wire).</summary>
    Third = 2,

    /// <summary>The fourth (4 on the wire).</summary>
    Fourth = 3,

    /// <summary>The last, which is the fourth or the fifth (5 on the wire).</summary>
    Last = 4,
}
