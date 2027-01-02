// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Requests;

namespace CopyHosts;

/// <summary>
/// Copies the hosts of a group on one server, each under its name with a suffix, and checks the
/// copies.
/// </summary>
internal sealed class GroupCopy(ZabbixClient zabbix, TimeProvider time)
{
    public const string Suffix = "-copy";

    /// <summary>
    /// The group's hosts: the copies, or the hosts that aren't one. Empty when the group doesn't
    /// exist.
    /// </summary>
    public async Task<List<ZabbixHost>> FindAsync(
        string group,
        bool copies,
        CancellationToken cancellationToken)
    {
        List<ZabbixHost> found = [];
        if (await zabbix.HostGroups.FindByNameAsync(group, cancellationToken)
            is not { GroupId: { } groupId })
        {
            return found;
        }

        // await foreach reads the query page by page, so a group of any size is never one reply.
        await foreach (ZabbixHost host in zabbix.Hosts
            .Where(host => host.GroupId == groupId)
            .Select(host => new ZabbixHost { HostId = host.HostId, HostName = host.HostName })
            .AsAsyncEnumerable(cancellationToken))
        {
            if (host.HostName!.EndsWith(Suffix, StringComparison.Ordinal) == copies)
                found.Add(host);
        }

        return found;
    }

    /// <summary>The hosts with their items, rules and triggers, as one document.</summary>
    public Task<ZabbixConfigurationDocument> ExportAsync(
        IEnumerable<ZabbixHost> hosts,
        CancellationToken cancellationToken)
        => zabbix.Configuration.ExportDocumentAsync(
            new ZabbixConfigurationExportOptionRequest
            {
                Hosts = [.. hosts.Select(host => host.HostId!.Value)]
            },
            cancellationToken);

    /// <summary>
    /// Imports the document with each host renamed: a copy that is missing is created, and one that
    /// exists updated.
    /// </summary>
    public async Task ImportAsync(
        ZabbixConfigurationDocument export,
        IEnumerable<ZabbixHost> hosts,
        CancellationToken cancellationToken)
    {
        ZabbixConfigurationDocument renamed = hosts.Aggregate(
            export,
            (document, host) => document.RenameHost(host.HostName!, host.HostName + Suffix));
        await zabbix.Configuration.ImportDocumentAsync(renamed, cancellationToken);
    }

    /// <summary>
    /// How many items each host and its copy have, all asked in one HTTP request.
    /// </summary>
    public async Task<List<ItemCount>> CountItemsAsync(
        IEnumerable<ZabbixHost> hosts,
        CancellationToken cancellationToken)
    {
        await using ZabbixBatch batch = zabbix.CreateBatch();
        List<(string Host, ZabbixBatchCall<int> Source, ZabbixBatchCall<int> Copy)> calls = [];
        foreach (ZabbixHost host in hosts)
        {
            string name = host.HostName!;
            calls.Add((name,
                batch.Add(z => z.Items
                    .Where(item => item.HostName == name)
                    .CountAsync(cancellationToken)),
                batch.Add(z => z.Items
                    .Where(item => item.HostName == name + Suffix)
                    .CountAsync(cancellationToken))));
        }

        await batch.SendAsync(cancellationToken);
        return
        [
            .. calls.Select(call => new ItemCount(call.Host, call.Source.Value, call.Copy.Value))
        ];
    }

    /// <summary>
    /// Stores the values through the API and returns the ones still refused after the last attempt.
    /// The server refuses a value of an item its configuration cache doesn't have yet, so what it
    /// refused, and only that, is sent again.
    /// </summary>
    public async Task<List<ZabbixValue>> PushAsync(
        IEnumerable<ZabbixValue> values,
        int attempts,
        TimeSpan wait,
        CancellationToken cancellationToken)
    {
        List<ZabbixValue> refused = [.. values];
        for (int attempt = 1; ; attempt++)
        {
            ZabbixHistoryPushResult result = await zabbix.History.PushAsync(
                refused,
                cancellationToken);
            // one per value, in the order sent
            IReadOnlyList<ZabbixHistoryPushResultValue> rows = result.Values ?? [];
            refused =
            [
                .. refused.Where((_, row) => row >= rows.Count || rows[row].Error is not null)
            ];
            if (refused.Count == 0 || attempt >= attempts)
                return refused;
            await Task.Delay(wait, time, cancellationToken);
        }
    }
}

/// <summary>The number of items of a host and of its copy.</summary>
internal sealed record ItemCount(string Host, long Source, long Copy);
