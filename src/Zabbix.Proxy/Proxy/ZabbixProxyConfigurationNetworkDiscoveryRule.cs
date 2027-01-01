// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>
/// A network discovery rule the proxy runs, as the server's <c>drules</c> table sends it, with its checks. The server sends
/// the enabled rules only: a rule that was disabled, deleted or given to another proxy leaves the configuration.
/// </summary>
public sealed record ZabbixProxyConfigurationNetworkDiscoveryRule
{
    /// <summary>Initializes a rule.</summary>
    /// <param name="networkDiscoveryRuleId">The rule's id: what a discovered host is reported under.</param>
    /// <param name="name">The rule's name.</param>
    /// <param name="ipRange">The addresses to scan, as Zabbix writes them.</param>
    /// <param name="delay">The time between scans, a macro unresolved.</param>
    /// <param name="checks">The rule's checks.</param>
    public ZabbixProxyConfigurationNetworkDiscoveryRule(ZabbixNetworkDiscoveryRuleId networkDiscoveryRuleId, string name, string ipRange, ZabbixDuration delay,
        IReadOnlyList<ZabbixProxyConfigurationNetworkDiscoveryCheck> checks)
    {
        NetworkDiscoveryRuleId = networkDiscoveryRuleId;
        Name = name;
        IPRange = ipRange;
        Delay = delay;
        Checks = checks;
    }

    /// <summary>Gets the rule's id: what a <see cref="ZabbixProxyDiscoveredHost"/> is reported under.</summary>
    public ZabbixNetworkDiscoveryRuleId NetworkDiscoveryRuleId { get; init; }

    /// <summary>Gets the rule's name, which is unique on the server.</summary>
    public string Name { get; init; }

    /// <summary>Gets the addresses to scan, as Zabbix writes them: <c>192.0.2.1-20,198.51.100.0/24</c>.</summary>
    public string IPRange { get; init; }

    /// <summary>Gets the time between scans, a macro unresolved.</summary>
    public ZabbixDuration Delay { get; init; }

    /// <summary>Gets how many checks may run at once; 0 sets no limit.</summary>
    public int ConcurrencyMax { get; init; }

    /// <summary>Gets the rule's checks.</summary>
    public IReadOnlyList<ZabbixProxyConfigurationNetworkDiscoveryCheck> Checks { get; init; }

    /// <summary>Whether <paramref name="other"/> is the same rule: every member equal, the checks in the same order.</summary>
    /// <param name="other">The rule to compare with this one; <see langword="null"/> is never equal.</param>
    /// <returns><see langword="true"/> when every member holds the same value; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixProxyConfigurationNetworkDiscoveryRule? other)
        => other is not null && NetworkDiscoveryRuleId == other.NetworkDiscoveryRuleId && string.Equals(Name, other.Name, StringComparison.Ordinal)
            && string.Equals(IPRange, other.IPRange, StringComparison.Ordinal) && Delay == other.Delay && ConcurrencyMax == other.ConcurrencyMax
            && ZabbixValueEquality.ListEqual(Checks, other.Checks);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(NetworkDiscoveryRuleId);
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(IPRange, StringComparer.Ordinal);
        hash.Add(Delay);
        hash.Add(ConcurrencyMax);
        ZabbixValueEquality.AddList(ref hash, Checks);
        return hash.ToHashCode();
    }
}
