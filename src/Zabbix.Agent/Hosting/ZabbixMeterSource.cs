// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Hosting;

/// <summary>
/// A push agent's meters as values: every <see cref="ZabbixMeterOptions.Interval"/>, it closes an interval of the agent's
/// listener and yields what the interval sends, for the agent's host, and each meter's and instrument's discovery rows when
/// they change and at least once an hour, so a trapper discovery rule created later still gets them. A stop closes the
/// interval it cuts short, and the source ends after yielding it, so what was recorded since the last close is sent too.
/// </summary>
/// <remarks>
/// It pulls rather than polls: an interval can hold thousands of values at once (a series per tag combination, seven keys per
/// histogram), and a poll's buffer would shed them while the pump catches up. The agent's store, with its own limit and
/// <c>FullMode</c>, is the only buffer. A tick the pump missed merges into the next interval: running totals lose nothing,
/// and that interval's statistics cover the longer time. The pump reads a source to its end within the drain window once
/// its token stops it, so the last interval reaches the store before the drain.
/// </remarks>
internal sealed class ZabbixMeterSource(ZabbixMeterListener listener, string agent, string? hostName, TimeSpan interval, TimeProvider time, ILogger logger) : IAsyncEnumerable<ZabbixValue>
{
    private static readonly TimeSpan s_rediscovery = TimeSpan.FromHours(1);

    public async IAsyncEnumerator<ZabbixValue> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        using var timer = new PeriodicTimer(interval, time);
        var sent = new Dictionary<ZabbixItemKey, (string Json, DateTimeOffset At)>();
        bool warned = false;
        for (bool stopping = false; !stopping;)
        {
            try
            {
                stopping = !await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                stopping = true;                                                     // the stop closes the interval it cuts short
            }
            DateTimeOffset now = time.GetUtcNow();
            ZabbixMeterInterval closed = listener.Collect(now);
            if (string.IsNullOrWhiteSpace(hostName))
            {
                // A rule in configuration can enable meters for an agent set up with no host of its own.
                if (closed.Sends.Count > 0 && !warned)
                {
                    warned = true;
                    AgentLog.MeterHostMissing(logger, agent);
                }
                continue;
            }
            foreach ((ZabbixItemKey key, string value) in closed.Sends) yield return new ZabbixValue(hostName, key, value, now);
            foreach ((ZabbixItemKey key, string json) in listener.DiscoveryValues())
            {
                if (sent.TryGetValue(key, out (string Json, DateTimeOffset At) last) && string.Equals(last.Json, json, StringComparison.Ordinal) && now - last.At < s_rediscovery) continue;
                sent[key] = (json, now);
                yield return new ZabbixValue(hostName, key, json, now);
            }
        }
    }
}
