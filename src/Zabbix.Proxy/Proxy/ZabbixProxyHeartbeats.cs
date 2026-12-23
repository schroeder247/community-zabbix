// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>
/// Which of the proxy's hosts have a live active agent, by the heartbeats it sends (<c>avail_manager.c</c>): available while
/// one came within twice the interval it announced, unavailable after. A change goes to the server with the next page, and
/// every host's state again each five minutes, because the server forgets a proxy's hosts it hasn't heard of for ten.
/// </summary>
internal sealed class ZabbixProxyHeartbeats(TimeProvider time)
{
    /// <summary>How often every host's state is sent, changed or not.</summary>
    internal static TimeSpan ResendEvery { get; } = TimeSpan.FromMinutes(5);

    /// <summary>The longest interval an agent may announce (<c>ZBX_AGENT_HEARTBEAT_FREQUENCY_MAX</c>).</summary>
    internal const int LongestInterval = 3600;

    private readonly Lock _gate = new();
    private readonly Dictionary<ZabbixHostId, Agent> _agents = [];
    private long _sentAll = time.GetTimestamp();

    // Told is what the server last took of it; none before the first.
    private readonly record struct Agent(TimeSpan Interval, long Heard, ZabbixAvailability? Told);

    /// <summary>A host's agent said it is alive, and will again within <paramref name="interval"/>.</summary>
    public void Heard(ZabbixHostId host, TimeSpan interval)
    {
        lock (_gate) _agents[host] = new Agent(interval, time.GetTimestamp(), _agents.TryGetValue(host, out Agent held) ? held.Told : null);
    }

    /// <summary>Forgets the hosts a configuration no longer has, or no longer monitors.</summary>
    public void Keep(ZabbixProxyConfiguration config)
    {
        lock (_gate)
            foreach (ZabbixHostId gone in _agents.Keys.Where(host => !config.Hosts.TryGetValue(host, out ZabbixProxyConfigurationHost? held) || held.Status != ZabbixHostStatus.Enabled).ToList())
                _ = _agents.Remove(gone);
    }

    /// <summary>What the server is to be told now: the hosts whose state changed, or all of them when that is due.</summary>
    /// <returns>The rows, and whether they are all of them, for <see cref="Taken"/>.</returns>
    public (List<ZabbixProxyHostAvailabilityItem> Rows, bool All) Due()
    {
        long now = time.GetTimestamp();
        lock (_gate)
        {
            bool all = time.GetElapsedTime(_sentAll, now) >= ResendEvery;
            var rows = new List<ZabbixProxyHostAvailabilityItem>();
            foreach ((ZabbixHostId host, Agent agent) in _agents)
            {
                ZabbixAvailability state = time.GetElapsedTime(agent.Heard, now) <= agent.Interval * 2 ? ZabbixAvailability.True : ZabbixAvailability.False;
                if (all || agent.Told != state) rows.Add(new ZabbixProxyHostAvailabilityItem(host, state));
            }
            return (rows, all);
        }
    }

    /// <summary>The server took them.</summary>
    public void Taken(IReadOnlyList<ZabbixProxyHostAvailabilityItem> rows, bool all)
    {
        lock (_gate)
        {
            if (all) _sentAll = time.GetTimestamp();
            foreach (ZabbixProxyHostAvailabilityItem row in rows)
                if (_agents.TryGetValue(row.HostId, out Agent held)) _agents[row.HostId] = held with { Told = row.ActiveAvailable };
        }
    }
}
