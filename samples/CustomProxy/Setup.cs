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

/// <summary>What <c>--setup</c> created, by id.</summary>
internal sealed record SetupResult(ZabbixProxyId ProxyId, ZabbixHostGroupId GroupId, ZabbixHostId HostId, ZabbixDiscoveryRuleId RuleId);

/// <summary>
/// What <c>--setup</c> creates through the API: the proxy, active; a host it monitors; and on the host the discovery rule
/// <c>sites.discovery</c>, with item prototypes for each site's status and time and a trigger prototype on the status. The
/// rule and the items are External checks, which the proxy answers itself.
/// </summary>
internal static class Setup
{
    /// <summary>Creates the proxy, the host and its rule.</summary>
    /// <param name="zabbix">The API.</param>
    /// <param name="names">What to call them.</param>
    /// <param name="discovery">How often the rule discovers the sites.</param>
    /// <param name="checks">How often each site is checked.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Their ids.</returns>
    public static async Task<SetupResult> RunAsync(ZabbixClient zabbix, SetupNames names, ZabbixInterval discovery, ZabbixInterval checks, CancellationToken cancellationToken)
    {
        var proxyId = await zabbix.Proxies.CreateAsync(names.Proxy, ZabbixProxyOperatingMode.Active, cancellationToken);
        var groupId = await zabbix.HostGroups.CreateAsync(names.Group, cancellationToken);
        var hostId = await zabbix.Hosts.CreateAsync(names.Host, [groupId], host =>
        {
            host.MonitoredBy = ZabbixMonitoredBy.Proxy;
            host.ProxyId = proxyId;
        }, cancellationToken);
        var ruleId = await zabbix.DiscoveryRules.CreateAsync(hostId, "Sites", ZabbixItemType.External, ZabbixItemKey.Parse("sites.discovery"),
            rule => rule.Delay = discovery, cancellationToken);
        await zabbix.ItemPrototypes.CreateAsync(
        [
            new ZabbixItemPrototypeCreateRequest(hostId, ruleId, "{#SITE}: HTTP status", ZabbixItemType.External, ZabbixItemKey.Parse("site.http.status[{#SITE}]"), ZabbixItemValueType.Unsigned)
            {
                Delay = checks,
            },
            new ZabbixItemPrototypeCreateRequest(hostId, ruleId, "{#SITE}: response time", ZabbixItemType.External, ZabbixItemKey.Parse("site.http.time[{#SITE}]"), ZabbixItemValueType.Float)
            {
                Delay = checks,
                Units = "s",
            },
        ], cancellationToken);
        await zabbix.TriggerPrototypes.CreateAsync("{#SITE} answers with an error", $"last(/{names.Host}/site.http.status[{{#SITE}}])>=400",
            trigger => trigger.Severity = ZabbixSeverity.Average, cancellationToken);
        return new SetupResult(proxyId, groupId, hostId, ruleId);
    }
}
