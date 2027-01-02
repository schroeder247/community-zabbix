// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Requests;
using Microsoft.Extensions.Options;

namespace WindowsHostDiscovery;

/// <summary>
/// Makes Zabbix's hosts match the computers: reads the hosts, makes a <see cref="HostPlan"/>, and
/// carries it out.
/// </summary>
internal sealed partial class HostSync(
    ZabbixClient zabbix,
    IOptions<DiscoveryOptions> options,
    ILogger<HostSync> logger)
{
    // Up to 200 hosts a call. When the server refuses a call, Bisect finds the host it was about,
    // and the others still land.
    private static readonly ZabbixBatchOptions s_batch = new()
    {
        BatchSize = 200,
        FailurePolicy = ZabbixBatchFailurePolicy.Bisect
    };

    /// <summary>Runs one pass.</summary>
    /// <exception cref="ZabbixApiException">The server refused the caller, for example its
    /// token.</exception>
    /// <exception cref="HttpRequestException">The server didn't answer.</exception>
    public async Task RunAsync(IEnumerable<Computer> computers, CancellationToken cancellationToken)
    {
        DiscoveryOptions settings = options.Value;
        HostPlan plan = HostPlan.Make(computers, await ReadHostsAsync(cancellationToken), settings);
        if (plan.Withheld.Count > 0)
        {
            LogWithheld(
                logger,
                plan.Withheld.Count,
                settings.MaxMissing,
                string.Join(", ", plan.Withheld.Take(10).Select(host => host.HostName)));
        }
        if (settings.DryRun)
        {
            foreach (Computer computer in plan.Create)
                LogWouldCreate(logger, computer.Name, HostPlan.GroupOf(computer, settings));
            foreach (HostUpdate update in plan.Update)
                LogWouldUpdate(logger, update.Host.HostName, update.Describe());
            return;
        }

        if (plan.Create.Count == 0 && plan.Update.Count == 0)
            return;
        Dictionary<string, ZabbixHostGroupId> groups = await EnsureGroupsAsync(
            plan.Create
                .Select(computer => HostPlan.GroupOf(computer, settings))
                .Concat(plan.Update.Select(update => update.Group).OfType<string>()),
            cancellationToken);
        // Updates first: a rename may free the name a new host takes.
        await UpdateAsync(plan.Update, groups, cancellationToken);
        await CreateAsync(plan.Create, groups, cancellationToken);
    }

    /// <summary>
    /// Deletes every host the service made, with its history, and the groups below the root that
    /// are then empty.
    /// </summary>
    public async Task DeleteAllAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ZabbixHost> hosts = await ReadHostsAsync(cancellationToken);
        if (hosts.Count > 0)
        {
            await zabbix.Hosts.DeleteAsync(
                hosts.Select(host => host.HostId!.Value),
                cancellationToken);
        }
        IReadOnlyList<ZabbixHostGroup> groups = await zabbix.HostGroups
            .Where(group => group.Name.StartsWith(options.Value.RootGroup + "/"))
            .ToListAsync(cancellationToken);
        int deleted = 0;
        foreach (ZabbixHostGroup group in groups)
        {
            if (await zabbix.Hosts
                .Where(host => host.GroupId == group.GroupId!.Value)
                .AnyAsync(cancellationToken))
            {
                continue;
            }
            await zabbix.HostGroups.DeleteAsync(group.GroupId!.Value, cancellationToken);
            deleted++;
        }

        LogCleanedUp(logger, hosts.Count, deleted);
    }

    private Task<IReadOnlyList<ZabbixHost>> ReadHostsAsync(CancellationToken cancellationToken)
        => zabbix.Hosts
            .Where(host => host.Tags[HostPlan.IdTag].Exists())
            .Select(host => new ZabbixHost
            {
                HostId = host.HostId,
                HostName = host.HostName,
                Status = host.Status,
                Tags = host.Tags,
                HostGroups = host.HostGroups,
                Interfaces = host.Interfaces,
            })
            .ToListAsync(cancellationToken);

    private async Task<Dictionary<string, ZabbixHostGroupId>> EnsureGroupsAsync(
        IEnumerable<string> names,
        CancellationToken cancellationToken)
    {
        string[] wanted = [.. names.Distinct(StringComparer.Ordinal)];
        if (wanted.Length == 0)
            return [];
        Dictionary<string, ZabbixHostGroupId> groups = (await zabbix.HostGroups
            .Where(group => group.Name.In(wanted))
            .ToListAsync(cancellationToken))
            .ToDictionary(
                group => group.Name!,
                group => group.GroupId!.Value,
                StringComparer.Ordinal);
        foreach (string name in wanted.Where(name => !groups.ContainsKey(name)))
            groups[name] = await zabbix.HostGroups.CreateAsync(name, cancellationToken);
        return groups;
    }

    private async Task CreateAsync(
        IReadOnlyList<Computer> computers,
        Dictionary<string, ZabbixHostGroupId> groups,
        CancellationToken cancellationToken)
    {
        if (computers.Count == 0)
            return;
        List<ZabbixHostTemplateRequest> templates = [];
        foreach (string name in options.Value.Templates)
        {
            // throws when there's none
            templates.Add(
                (await zabbix.Templates.GetByNameAsync(name, cancellationToken)).TemplateId!.Value);
        }
        List<ZabbixHostCreateRequest> requests =
        [
            .. computers.Select(computer => new ZabbixHostCreateRequest(
                computer.Name,
                [groups[HostPlan.GroupOf(computer, options.Value)]])
            {
                Interfaces = [ZabbixInterface.Agent(computer.DnsName!)],
                Templates = templates,
                Tags =
                [
                    (HostPlan.IdTag, computer.Id.ToString()),
                    .. computer.OperatingSystem is { } os
                        ? [new(HostPlan.OperatingSystemTag, os)]
                        : Array.Empty<ZabbixTagRequest>()
                ],
            })
        ];
        HashSet<ZabbixHostCreateRequest> refused = await SendAsync(
            requests,
            request => request.HostName,
            zabbix.Hosts.CreateAsync,
            cancellationToken);
        foreach (ZabbixHostCreateRequest request in requests.Where(r => !refused.Contains(r)))
        {
            LogCreated(logger, request.HostName);
        }
    }

    private async Task UpdateAsync(
        IReadOnlyList<HostUpdate> updates,
        Dictionary<string, ZabbixHostGroupId> groups,
        CancellationToken cancellationToken)
    {
        if (updates.Count == 0)
            return;
        Dictionary<ZabbixHostId, HostUpdate> byId =
            updates.ToDictionary(update => update.Host.HostId!.Value);
        // host.update replaces the lists it's given, so each one is sent with what others put
        // there.
        List<ZabbixHostUpdateRequest> requests =
        [
            .. updates
                .Where(update =>
                    update is not { HostName: null, Group: null, Status: null, Tags.Count: 0 })
                .Select(update => new ZabbixHostUpdateRequest(update.Host.HostId!.Value)
                {
                    HostName = update.HostName,
                    Status = update.Status,
                    Tags = update.Tags.Count == 0 ? null : MergeTags(update),
                    Groups = update.Group is null
                        ? null
                        : MergeGroups(update, groups[update.Group]),
                })
        ];
        HashSet<ZabbixHostUpdateRequest> refusedHosts = requests.Count == 0
            ? []
            : await SendAsync(
                requests,
                request => byId[request.HostId].Host.HostName,
                zabbix.Hosts.UpdateAsync,
                cancellationToken);

        List<ZabbixHostInterfaceUpdateRequest> interfaces =
        [
            .. updates
                .Where(update => update.DnsName is not null)
                .Select(update => new ZabbixHostInterfaceUpdateRequest(
                    update.AgentInterface!.InterfaceId!.Value)
                {
                    HostId = update.Host.HostId,
                    Dns = update.DnsName
                })
        ];
        HashSet<ZabbixHostInterfaceUpdateRequest> refusedInterfaces = interfaces.Count == 0
            ? []
            : await SendAsync(
                interfaces,
                request => byId[request.HostId!.Value].Host.HostName,
                zabbix.HostInterfaces.UpdateAsync,
                cancellationToken);

        HashSet<ZabbixHostId> refused =
        [
            .. refusedHosts.Select(request => request.HostId),
            .. refusedInterfaces.Select(request => request.HostId!.Value)
        ];
        foreach (HostUpdate update in updates
            .Where(update => !refused.Contains(update.Host.HostId!.Value)))
        {
            LogUpdated(logger, update.Host.HostName, update.Describe());
        }
    }

    private static ZabbixTagRequest[] MergeTags(HostUpdate update) =>
    [
        .. update.Host.Tags!
            .Where(tag => !update.Tags.ContainsKey(tag.Tag!))
            .Select(tag => new ZabbixTagRequest(tag.Tag!, tag.Value ?? string.Empty)),
        .. update.Tags
            .Where(tag => tag.Value is not null)
            .Select(tag => new ZabbixTagRequest(tag.Key, tag.Value!)),
    ];

    private ZabbixHostGroupRequest[] MergeGroups(HostUpdate update, ZabbixHostGroupId group) =>
    [
        group,
        .. update.Host.HostGroups!
            .Where(other => !HostPlan.IsOwnGroup(other.Name!, options.Value))
            .Select(other => new ZabbixHostGroupRequest(other)),
    ];

    // Sends the requests and returns those the server refused, each logged with the server's
    // reason. A refusal isn't worth repeating every minute, so the pass counts as done, and the
    // next change or full read tries again. Any other failure throws.
    private async Task<HashSet<T>> SendAsync<T, TId>(
        List<T> requests,
        Func<T, string?> name,
        Func<IEnumerable<T>, ZabbixBatchOptions?, CancellationToken, Task<IReadOnlyList<TId>>> send,
        CancellationToken cancellationToken)
    {
        try
        {
            await send(requests, s_batch, cancellationToken);
            return [];
        }
        catch (ZabbixBatchException<T> failed)
            when (failed.NotSent.Count == 0
                && failed.Failures.All(failure => failure.Value is ZabbixApiException
                {
                    Kind: not ZabbixApiErrorKind.Transient
                }))
        {
            foreach ((T request, Exception failure) in failed.Failures)
                LogRefused(logger, name(request), failure.Message);
            return [.. failed.Failed];
        }
    }

    [LoggerMessage(100, LogLevel.Information, "Created {Host}")]
    private static partial void LogCreated(ILogger logger, string host);

    [LoggerMessage(101, LogLevel.Information, "Updated {Host}: {Change}")]
    private static partial void LogUpdated(ILogger logger, string? host, string change);

    [LoggerMessage(102, LogLevel.Warning, "Zabbix refused {Host}: {Reason}")]
    private static partial void LogRefused(ILogger logger, string? host, string reason);

    [LoggerMessage(
        103,
        LogLevel.Error,
        "The computers of {Count} hosts are missing from the directory, more than the {Max} that Discovery:MaxMissing allows, so none was disabled: {Hosts}")]
    private static partial void LogWithheld(ILogger logger, int count, int max, string hosts);

    [LoggerMessage(104, LogLevel.Information, "Dry run: would create {Host} in {Group}")]
    private static partial void LogWouldCreate(ILogger logger, string host, string group);

    [LoggerMessage(105, LogLevel.Information, "Dry run: would update {Host}: {Change}")]
    private static partial void LogWouldUpdate(ILogger logger, string? host, string change);

    [LoggerMessage(106, LogLevel.Information, "Deleted {Hosts} host(s) and {Groups} group(s)")]
    private static partial void LogCleanedUp(ILogger logger, int hosts, int groups);
}
