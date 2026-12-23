// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>Specifies the request a value reached a proxy's trapper in, which decides the items it may be a value of.</summary>
public enum ZabbixProxyTrapRequest
{
    /// <summary><c>sender data</c>, as <c>zabbix_sender</c> sends it: a value of a trapper item, or of an HTTP agent item that allows traps.</summary>
    SenderData = 0,

    /// <summary><c>agent data</c>, as an active agent sends it: a value of an active agent item.</summary>
    AgentData = 1,
}
