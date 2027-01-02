// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace BlazorConsole.Management;

/// <summary>What the console runs: the SDK's agents and proxies.</summary>
public enum ComponentKind
{
    /// <summary>
    /// An agent that asks the server for its items, and sends the answers
    /// (<c>ZabbixActiveAgent</c>).
    /// </summary>
    ActiveAgent,

    /// <summary>An agent the server polls (<c>ZabbixPassiveAgent</c>).</summary>
    PassiveAgent,

    /// <summary>
    /// An agent that sends values of its own on a schedule (<c>ZabbixPushAgent</c>).
    /// </summary>
    PushAgent,

    /// <summary>A proxy that connects to the server (<c>ZabbixActiveProxy</c>).</summary>
    ActiveProxy,

    /// <summary>A proxy the server connects to (<c>ZabbixPassiveProxy</c>).</summary>
    PassiveProxy,
}
