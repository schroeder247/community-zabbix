// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Hosting;

/// <summary>Constants of the agent protocol.</summary>
internal static class ZabbixWire
{
    /// <summary>
    /// The agent protocol version this implementation advertises. It clears the legacy response
    /// branches in <c>src/libs/zbxtrapper/active.c</c> (pre-4.4, 4.4/5.0 and pre-6.0.4).
    /// </summary>
    public const string AgentVersion = "7.4.0";

    /// <summary>The variant: 2 is agent 2.</summary>
    public const int AgentVariant = 2;
}
