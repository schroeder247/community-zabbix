// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;

namespace ClientTests;

/// <summary>
/// The application's code under test: it reads hosts through the API client, sends a value through
/// the wire client, and sets up an agent that sends the busy count on a schedule.
/// </summary>
internal sealed class HostReport(ZabbixClient zabbix)
{
    public static ZabbixItemKey<long> BusyHostsKey { get; } = new("app.busy.hosts");

    /// <summary>The visible name of every host, sorted.</summary>
    public async Task<IReadOnlyList<string>> NamesAsync(
        CancellationToken cancellationToken = default)
    {
        var hosts = await zabbix.Hosts
            .Select(host => new { host.HostName, host.VisibleName })
            .ToListAsync(cancellationToken);
        return
        [
            .. hosts
                .Select(host => host.VisibleName ?? host.HostName ?? "")
                .Order(StringComparer.Ordinal)
        ];
    }

    /// <summary>
    /// The hosts whose one-minute load is above <paramref name="threshold"/>. A host the API
    /// refuses to read is left out.
    /// </summary>
    public async Task<IReadOnlyList<string>> BusyAsync(
        double threshold,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> names = await zabbix.Hosts
            .Select(host => host.HostName!)
            .ToListAsync(cancellationToken);
        List<string> busy = [];
        foreach (string name in names)
        {
            try
            {
                if (await zabbix.Hosts.ByName(name)
                    .GetLastAsync(ZabbixItemKeys.Cpu.Load(), cancellationToken) > threshold)
                {
                    busy.Add(name);
                }
            }
            catch (ZabbixApiException)
            {
                // The host has no load item, or this token may not read it: the report goes on
                // without it.
            }
        }

        return busy;
    }

    /// <summary>
    /// Sends how many hosts are busy to a trapper item of <paramref name="hostName"/>.
    /// </summary>
    public static async Task<bool> SendBusyCountAsync(
        ZabbixWireClient wire,
        string hostName,
        int count,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wire);
        ZabbixSenderResponse sent = await wire.SendAsync(
            hostName,
            BusyHostsKey,
            count,
            cancellationToken);
        return sent.Failed == 0;
    }

    /// <summary>
    /// An agent for <paramref name="hostName"/> that sends <paramref name="busyCount"/> to
    /// <paramref name="server"/> every minute. The caller adds what its host gives it, a clock,
    /// logging and meters, and builds it.
    /// </summary>
    public static ZabbixPushAgentBuilder Agent(
        string hostName,
        EndPoint server,
        Func<long> busyCount)
        => ZabbixPushAgent.CreateBuilder(hostName)
            .AddServerActive(server)
            .AddPoll(BusyHostsKey, TimeSpan.FromMinutes(1), busyCount);
}
