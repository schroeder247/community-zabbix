// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Requests;

namespace CustomProxy;

/// <summary>The names <c>--setup</c> gives: the proxy, the host group and the host.</summary>
internal sealed record SetupNames(string Proxy, string Group, string Host);

/// <summary>What <c>--setup</c> found or created, by id.</summary>
internal sealed record SetupResult(
    ZabbixProxyId ProxyId,
    ZabbixHostGroupId GroupId,
    ZabbixHostId HostId,
    ZabbixDiscoveryRuleId RuleId)
{
    /// <summary>What this run created, in words; what was there already isn't listed.</summary>
    public IReadOnlyList<string> Created { get; init; } = [];
}

/// <summary>
/// What <c>--setup</c> creates through the API: the proxy, active; a host it monitors; and on the
/// host the discovery rule <c>sites.discovery</c>, with item prototypes for each site's status and
/// time and a trigger prototype on the status. The rule and the items are External checks, which
/// the proxy answers itself. Each object is created only when the server doesn't have it, so a
/// second run creates nothing, and a run after you add a prototype here creates that prototype.
/// </summary>
internal static class Setup
{
    private const string RuleKey = "sites.discovery";
    private const string TriggerName = "{#SITE} answers with an error";

    /// <summary>Creates what's missing of the proxy, the host and its rule.</summary>
    /// <param name="zabbix">The API.</param>
    /// <param name="names">What to call them.</param>
    /// <param name="discovery">How often the rule discovers the sites.</param>
    /// <param name="checks">How often each site is checked.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Their ids, and what was created.</returns>
    public static async Task<SetupResult> RunAsync(
        ZabbixClient zabbix,
        SetupNames names,
        ZabbixInterval discovery,
        ZabbixInterval checks,
        CancellationToken cancellationToken)
    {
        List<string> created = [];

        ZabbixProxyId proxyId;
        if (await zabbix.Proxies.FindByNameAsync(names.Proxy, cancellationToken)
            is { ProxyId: { } proxy })
        {
            proxyId = proxy;
        }
        else
        {
            proxyId = await zabbix.Proxies.CreateAsync(
                names.Proxy,
                ZabbixProxyOperatingMode.Active,
                cancellationToken);
            created.Add($"proxy {names.Proxy} ({proxyId})");
        }

        ZabbixHostGroupId groupId;
        if (await zabbix.HostGroups.FindByNameAsync(names.Group, cancellationToken)
            is { GroupId: { } group })
        {
            groupId = group;
        }
        else
        {
            groupId = await zabbix.HostGroups.CreateAsync(names.Group, cancellationToken);
            created.Add($"host group {names.Group} ({groupId})");
        }

        ZabbixHostId hostId;
        if (await zabbix.Hosts.FindByNameAsync(names.Host, cancellationToken)
            is { HostId: { } host })
        {
            hostId = host;
        }
        else
        {
            hostId = await zabbix.Hosts.CreateAsync(
                names.Host,
                [groupId],
                request =>
                {
                    request.MonitoredBy = ZabbixMonitoredBy.Proxy;
                    request.ProxyId = proxyId;
                },
                cancellationToken);
            created.Add($"host {names.Host} ({hostId}), monitored by the proxy");
        }

        ZabbixDiscoveryRuleId ruleId;
        var rules = await zabbix.DiscoveryRules
            .Where(rule => rule.HostId == hostId)
            .ToListAsync(cancellationToken);
        if (rules.FirstOrDefault(rule => $"{rule.Key}" == RuleKey) is { ItemId: { } rule })
        {
            ruleId = rule;
        }
        else
        {
            ruleId = await zabbix.DiscoveryRules.CreateAsync(
                hostId,
                "Sites",
                ZabbixItemType.External,
                ZabbixItemKey.Parse(RuleKey),
                request => request.Delay = discovery,
                cancellationToken);
            created.Add($"discovery rule {RuleKey} ({ruleId}), every {discovery}");
        }

        // The prototypes the rule should have. Add one here and run --setup again: only the new one
        // is created.
        ZabbixItemPrototypeCreateRequest[] prototypes =
        [
            new(
                hostId,
                ruleId,
                "{#SITE}: HTTP status",
                ZabbixItemType.External,
                ZabbixItemKey.Parse("site.http.status[{#SITE}]"),
                ZabbixItemValueType.Unsigned)
            {
                Delay = checks,
            },
            new(
                hostId,
                ruleId,
                "{#SITE}: response time",
                ZabbixItemType.External,
                ZabbixItemKey.Parse("site.http.time[{#SITE}]"),
                ZabbixItemValueType.Float)
            {
                Delay = checks,
                Units = "s",
            },
        ];
        var existing = await zabbix.ItemPrototypes
            .Where(prototype => prototype.DiscoveryId == ruleId)
            .ToListAsync(cancellationToken);
        HashSet<string> keys = [.. existing.Select(prototype => $"{prototype.Key}")];
        ZabbixItemPrototypeCreateRequest[] missing =
        [
            .. prototypes.Where(prototype => !keys.Contains($"{prototype.Key}"))
        ];
        if (missing.Length > 0)
        {
            await zabbix.ItemPrototypes.CreateAsync(missing, cancellationToken);
            created.AddRange(
                missing.Select(prototype => $"item prototype {prototype.Key}, every {checks}"));
        }

        var triggers = await zabbix.TriggerPrototypes
            .Where(trigger => trigger.HostId == hostId)
            .ToListAsync(cancellationToken);
        if (!triggers.Any(trigger => trigger.Name == TriggerName))
        {
            await zabbix.TriggerPrototypes.CreateAsync(
                TriggerName,
                $"last(/{names.Host}/site.http.status[{{#SITE}}])>=400",
                trigger => trigger.Severity = ZabbixSeverity.Average,
                cancellationToken);
            created.Add($"trigger prototype \"{TriggerName}\"");
        }

        return new SetupResult(proxyId, groupId, hostId, ruleId) { Created = created };
    }

    /// <summary>
    /// Deletes what <see cref="RunAsync"/> creates: the host, with its rule and everything
    /// discovered from it, then the proxy, then the host group when no other host is in it.
    /// </summary>
    /// <param name="zabbix">The API.</param>
    /// <param name="names">What they are called.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What was deleted, in words.</returns>
    public static async Task<IReadOnlyList<string>> RemoveAsync(
        ZabbixClient zabbix,
        SetupNames names,
        CancellationToken cancellationToken)
    {
        List<string> deleted = [];
        if (await zabbix.Hosts.FindByNameAsync(names.Host, cancellationToken)
            is { HostId: { } hostId })
        {
            await zabbix.Hosts.DeleteAsync(hostId, cancellationToken);
            deleted.Add($"host {names.Host}");
        }

        if (await zabbix.Proxies.FindByNameAsync(names.Proxy, cancellationToken)
            is { ProxyId: { } proxyId })
        {
            await zabbix.Proxies.DeleteAsync(proxyId, cancellationToken);
            deleted.Add($"proxy {names.Proxy}");
        }

        if (await zabbix.HostGroups.FindByNameAsync(names.Group, cancellationToken)
            is { GroupId: { } groupId }
            && !await zabbix.Hosts
                .Where(host => host.GroupId == groupId)
                .AnyAsync(cancellationToken))
        {
            await zabbix.HostGroups.DeleteAsync(groupId, cancellationToken);
            deleted.Add($"host group {names.Group}");
        }

        return deleted;
    }
}
