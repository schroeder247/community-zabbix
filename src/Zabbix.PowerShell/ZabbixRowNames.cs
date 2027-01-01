// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The names a person knows a record's objects by, where the record holds only their ids and its <c>.get</c> has no select
/// option for them: a problem's hosts, a history value's, a trend's and a graph item's item and hosts, a token's user, a
/// value map's host or template. Each is put on the record as a note property its views show
/// (docs/adr/0031-human-centred-views.md): <c>Hosts</c>, host records as an item's <c>Hosts</c> are, <c>ItemName</c> and
/// <c>UserName</c>. The ids stay on the record.
/// </summary>
/// <remarks>
/// One <c>.get</c> for the ids of a page that no earlier page asked for. Best effort: an object the API doesn't return
/// (deleted since, or not readable) has no name, and an API that refuses the call, can't be reached or doesn't answer in
/// time leaves the records without them, since the read itself succeeded.
/// </remarks>
internal sealed class ZabbixRowNames(ZabbixClient client)
{
    // What each id asked for is named by; null for one the API did not return, which is not asked for again.
    private readonly Dictionary<ulong, ZabbixItem?> _items = [];
    private readonly Dictionary<ulong, IReadOnlyList<ZabbixHost>?> _triggerHosts = [];
    private readonly Dictionary<ulong, IReadOnlyList<ZabbixHost>?> _hosts = [];
    private readonly Dictionary<ulong, string?> _users = [];

    private static ZabbixOutput<ZabbixHost> HostNames => [ZabbixHostFields.HostId, ZabbixHostFields.HostName, ZabbixHostFields.VisibleName, ZabbixHostFields.Status];

    /// <summary>Whether a record of <typeparamref name="T"/> takes names.</summary>
    /// <typeparam name="T">The record.</typeparam>
    public static bool Names<T>() => typeof(T) == typeof(ZabbixProblem) || typeof(T) == typeof(ZabbixHistoryRecord) || typeof(T) == typeof(ZabbixTrendRecord)
        || typeof(T) == typeof(ZabbixGraphItem) || typeof(T) == typeof(ZabbixToken) || typeof(T) == typeof(ZabbixValueMap);

    /// <summary>Puts the names on <paramref name="rows"/>; nothing for a record that takes none.</summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="rows">The records read.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    public async Task NameAsync<T>(IReadOnlyList<T> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0) return;
        switch (rows)
        {
            case IReadOnlyList<ZabbixProblem> problems:
                await ReadTriggersAsync(problems.Where(problem => problem.ObjectType == ZabbixEventObject.Trigger).Select(problem => problem.ObjectId), cancellationToken).ConfigureAwait(false);
                await ReadItemsAsync(problems.Where(problem => problem.ObjectType == ZabbixEventObject.Item).Select(problem => problem.ObjectId), cancellationToken).ConfigureAwait(false);
                foreach (ZabbixProblem problem in problems)
                {
                    Note(problem, "Hosts", problem.ObjectType switch
                    {
                        ZabbixEventObject.Trigger => Of(_triggerHosts, problem.ObjectId),
                        ZabbixEventObject.Item => Of(_items, problem.ObjectId)?.Hosts,
                        _ => null,
                    });
                }
                break;
            case IReadOnlyList<ZabbixHistoryRecord> values:
                await NameByItemAsync(values, static value => value.ItemId?.Value, cancellationToken).ConfigureAwait(false);
                break;
            case IReadOnlyList<ZabbixTrendRecord> trends:
                await NameByItemAsync(trends, static trend => trend.ItemId?.Value, cancellationToken).ConfigureAwait(false);
                break;
            case IReadOnlyList<ZabbixGraphItem> drawn:
                await NameByItemAsync(drawn, static item => item.ItemId?.Value, cancellationToken).ConfigureAwait(false);
                break;
            case IReadOnlyList<ZabbixToken> tokens:
                await ReadAsync(_users, tokens.Select(token => token.UserId?.Value), async ids =>
                {
                    var parameters = new ZabbixUserGetParameters { UserIds = [.. ids], Output = [ZabbixUserFields.UserId, ZabbixUserFields.UserName] };
                    return (await client.Users.ListAsync(parameters, cancellationToken).ConfigureAwait(false)).Select(user => (user.UserId?.Value, user.UserName));
                }).ConfigureAwait(false);
                foreach (ZabbixToken token in tokens) Note(token, "UserName", Of(_users, token.UserId?.Value));
                break;
            case IReadOnlyList<ZabbixValueMap> maps:
                await ReadHostsAsync(maps.Select(map => map.HostId?.Value), cancellationToken).ConfigureAwait(false);
                foreach (ZabbixValueMap map in maps) Note(map, "Hosts", Of(_hosts, map.HostId?.Value));
                break;
        }
    }

    private async Task NameByItemAsync<T>(IReadOnlyList<T> rows, Func<T, ulong?> itemOf, CancellationToken cancellationToken)
        where T : class
    {
        await ReadItemsAsync(rows.Select(itemOf), cancellationToken).ConfigureAwait(false);
        foreach (T row in rows)
        {
            ZabbixItem? item = Of(_items, itemOf(row));
            Note(row, "ItemName", item?.Name);
            Note(row, "Hosts", item?.Hosts);
        }
    }

    // webitems: a web scenario's own items (web.test.time) have history too, and item.get leaves them out unless asked.
    private Task ReadItemsAsync(IEnumerable<ulong?> ids, CancellationToken cancellationToken) => ReadAsync(_items, ids, async wanted =>
    {
        var parameters = new ZabbixItemGetParameters { ItemIds = [.. wanted], WebItems = true, Output = [ZabbixItemFields.ItemId, ZabbixItemFields.Name], SelectHosts = HostNames };
        return (await client.Items.ListAsync(parameters, cancellationToken).ConfigureAwait(false)).Select(item => (item.ItemId?.Value, (ZabbixItem?)item));
    });

    private Task ReadTriggersAsync(IEnumerable<ulong?> ids, CancellationToken cancellationToken) => ReadAsync(_triggerHosts, ids, async wanted =>
    {
        var parameters = new ZabbixTriggerGetParameters { TriggerIds = [.. wanted], Output = [ZabbixTriggerFields.TriggerId], SelectHosts = HostNames };
        return (await client.Triggers.ListAsync(parameters, cancellationToken).ConfigureAwait(false)).Select(trigger => (trigger.TriggerId?.Value, trigger.Hosts));
    });

    // A value map's hostid is a host's or a template's: host.get answers the hosts, and template.get the rest, each as the
    // host record it is in Zabbix's own table.
    private Task ReadHostsAsync(IEnumerable<ulong?> ids, CancellationToken cancellationToken) => ReadAsync(_hosts, ids, async wanted =>
    {
        IReadOnlyList<ZabbixHost> hosts = await client.Hosts.ListAsync(new ZabbixHostGetParameters { HostIds = [.. wanted], Output = HostNames }, cancellationToken).ConfigureAwait(false);
        ulong[] rest = [.. wanted.Except(hosts.Select(host => host.HostId?.Value ?? 0))];
        if (rest.Length > 0)
        {
            var parameters = new ZabbixTemplateGetParameters { TemplateIds = [.. rest], Output = [ZabbixTemplateFields.TemplateId, ZabbixTemplateFields.HostName, ZabbixTemplateFields.VisibleName] };
            IReadOnlyList<ZabbixTemplate> templates = await client.Templates.ListAsync(parameters, cancellationToken).ConfigureAwait(false);
            hosts = [.. hosts, .. templates.Select(template => new ZabbixHost { HostId = template.TemplateId?.Value, HostName = template.HostName, VisibleName = template.VisibleName })];
        }
        return hosts.Select(host => (host.HostId?.Value, (IReadOnlyList<ZabbixHost>?)[host]));
    });

    // Asks for the ids not asked for before, and keeps what came back.
    private static async Task ReadAsync<T>(Dictionary<ulong, T?> known, IEnumerable<ulong?> ids, Func<ulong[], Task<IEnumerable<(ulong? Id, T? Name)>>> get)
        where T : class
    {
        ulong[] wanted = [.. ids.OfType<ulong>().Where(id => id != 0 && !known.ContainsKey(id)).Distinct()];
        if (wanted.Length == 0) return;
        foreach (ulong id in wanted) known[id] = null;
        try
        {
            foreach ((ulong? id, T? name) in await get(wanted).ConfigureAwait(false))
            {
                if (id is { } found) known[found] = name;
            }
        }
        catch (Exception failure) when (failure is ZabbixRefusedException or HttpRequestException or TimeoutException)
        {
            // Records without names: the read they came from stands on its own.
        }
    }

    private static T? Of<T>(Dictionary<ulong, T?> known, ulong? id)
        where T : class
        => id is { } value ? known.GetValueOrDefault(value) : null;

    // PowerShell keeps the note on the object itself, so it is there when the pipeline writes the record.
    private static void Note(object row, string name, object? value)
    {
        PSMemberInfoCollection<PSPropertyInfo> properties = PSObject.AsPSObject(row).Properties;
        properties.Remove(name);
        properties.Add(new PSNoteProperty(name, value));
    }
}
