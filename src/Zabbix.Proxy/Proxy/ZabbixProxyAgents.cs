// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Listening;

namespace Community.Zabbix.Proxy;

/// <summary>
/// What a proxy, active or passive, holds about the agents that report to it, in memory and for its own life: their data and
/// configuration sessions, the unknown ones offered to autoregistration, how far their logs were read, which of them are
/// alive, and which belong to another proxy of its group.
/// </summary>
/// <param name="name">The proxy's name as the server knows it.</param>
/// <param name="time">The clock.</param>
/// <param name="names">Looks up an unknown agent's DNS name and address; <see langword="null"/> looks nothing up.</param>
internal sealed class ZabbixProxyAgents(Func<string> name, TimeProvider time, ZabbixProxyNameLookup? names = null)
{
    /// <summary>The agents' value ids, de-duplicated per session.</summary>
    public ZabbixAgentSessions DataSessions { get; } = new(time);

    /// <summary>The configuration revision each session was last told in full; upstream keeps these apart from the data sessions.</summary>
    public ZabbixAgentSessions ConfigurationSessions { get; } = new(time);

    /// <summary>The unknown agents offered to the server's autoregistration.</summary>
    public ZabbixProxyAutoregistrations Autoregistrations { get; } = new(time, names);

    /// <summary>How far each log item was read.</summary>
    public ZabbixProxyLogPositions Positions { get; } = new();

    /// <summary>Which hosts' active agents are alive.</summary>
    public ZabbixProxyHeartbeats Heartbeats { get; } = new(time);

    /// <summary>Which hosts belong to another proxy of the group.</summary>
    public ZabbixProxyRedirects Redirects { get; } = new(name, time);

    /// <summary>The proxy admitted a configuration: what is held of the items and hosts it left out goes.</summary>
    public void Configured(ZabbixProxyConfiguration config)
    {
        Positions.Keep(config);
        Heartbeats.Keep(config);
    }
}
