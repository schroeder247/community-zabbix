// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

namespace WindowsHostDiscovery;

/// <summary>
/// What has to change in Zabbix for its hosts to match the computers. Making a plan changes
/// nothing.
/// </summary>
/// <param name="Create">The computers that need a host.</param>
/// <param name="Update">The hosts that need a change.</param>
/// <param name="Withheld">The hosts whose computers are missing, when there are too many to believe
/// it.</param>
internal sealed record HostPlan(
    IReadOnlyList<Computer> Create,
    IReadOnlyList<HostUpdate> Update,
    IReadOnlyList<ZabbixHost> Withheld)
{
    /// <summary>
    /// The tag that ties a host to its computer. A host without it isn't the service's and is never
    /// touched.
    /// </summary>
    public const string IdTag = "ad.guid";

    /// <summary>The tag with the computer's operating system.</summary>
    public const string OperatingSystemTag = "ad.os";

    /// <summary>
    /// The tag on a host the service disabled, with the reason. Only such a host is enabled again.
    /// </summary>
    public const string DisabledTag = "ad.disabled";

    /// <summary>Compares the computers with the hosts that have the <see cref="IdTag"/>.</summary>
    public static HostPlan Make(
        IEnumerable<Computer> computers,
        IEnumerable<ZabbixHost> hosts,
        DiscoveryOptions options)
    {
        Dictionary<Guid, Computer> wanted = computers
            .Where(computer => options.OrganizationalUnits.Count == 0
                || options.OrganizationalUnits.Any(computer.IsIn))
            .ToDictionary(computer => computer.Id);
        List<ZabbixHost> unmatched = [];
        List<HostUpdate> updates = [];
        foreach (ZabbixHost host in hosts)
        {
            if (Guid.TryParse(Tag(host, IdTag), out Guid id)
                && wanted.Remove(id, out Computer? computer))
            {
                Add(HostUpdate.For(host, computer, options));
            }
            else
            {
                unmatched.Add(host);
            }
        }

        // A machine that was installed again under its old name has a new account. It keeps its
        // host, and so its history.
        List<Computer> create = [];
        foreach (Computer computer in wanted.Values
            .Where(computer => computer.IsEnabled
                && computer.Name.Length > 0
                && computer.DnsName?.Length > 0))
        {
            ZabbixHost? former = unmatched.Find(host =>
                string.Equals(host.HostName, computer.Name, StringComparison.OrdinalIgnoreCase));
            if (former is not null)
            {
                unmatched.Remove(former);
                Add(HostUpdate.For(former, computer, options));
            }
            else
            {
                create.Add(computer);
            }
        }

        List<HostUpdate> missing =
        [
            .. unmatched.Select(HostUpdate.ForMissing).OfType<HostUpdate>()
        ];
        bool believable = missing.Count <= options.MaxMissing;
        if (believable)
            updates.AddRange(missing);
        return new HostPlan(
            create,
            updates,
            believable ? [] : [.. missing.Select(update => update.Host)]);

        void Add(HostUpdate? update)
        {
            if (update is not null)
                updates.Add(update);
        }
    }

    /// <summary>
    /// The group a computer's host is in: the root, and below it the computer's units.
    /// </summary>
    public static string GroupOf(Computer computer, DiscoveryOptions options)
        => computer.Path is { Length: > 0 } path
            ? $"{options.RootGroup}/{path}"
            : options.RootGroup;

    /// <summary>
    /// Whether a group is the root or below it, so the service's to take a host out of.
    /// </summary>
    public static bool IsOwnGroup(string group, DiscoveryOptions options)
        => group == options.RootGroup
            || group.StartsWith(options.RootGroup + "/", StringComparison.Ordinal);

    internal static string? Tag(ZabbixHost host, string name)
        => host.Tags?.FirstOrDefault(tag => tag.Tag == name)?.Value;
}

/// <summary>
/// The changes to one host. A member that is <see langword="null"/> stays as it is.
/// </summary>
internal sealed record HostUpdate(ZabbixHost Host)
{
    /// <summary>Its new technical name.</summary>
    public string? HostName { get; init; }

    /// <summary>Its new DNS name, for its main agent interface.</summary>
    public string? DnsName { get; init; }

    /// <summary>The group below the root it belongs in.</summary>
    public string? Group { get; init; }

    /// <summary>Whether it's monitored.</summary>
    public ZabbixHostStatus? Status { get; init; }

    /// <summary>
    /// The service's tags, by name, with <see langword="null"/> for one to remove.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Tags { get; init; } =
        new Dictionary<string, string?>();

    /// <summary>The main agent interface, whose DNS name the service keeps.</summary>
    public ZabbixHostInterface? AgentInterface
        => Host.Interfaces?.FirstOrDefault(i =>
            i is { Type: ZabbixInterfaceType.Agent, Main: ZabbixInterfacePriority.Primary });

    /// <summary>
    /// The change that makes a host match its computer, or <see langword="null"/> when it does.
    /// </summary>
    public static HostUpdate? For(ZabbixHost host, Computer computer, DiscoveryOptions options)
    {
        var tags = new Dictionary<string, string?>();
        Set(HostPlan.IdTag, computer.Id.ToString());
        Set(HostPlan.OperatingSystemTag, computer.OperatingSystem);
        ZabbixHostStatus? status = null;
        bool disabledByUs = HostPlan.Tag(host, HostPlan.DisabledTag) is not null;
        if (computer.IsEnabled && disabledByUs)
        {
            Set(HostPlan.DisabledTag, null);
            status = ZabbixHostStatus.Enabled;
        }
        else if (!computer.IsEnabled && !disabledByUs && host.Status == ZabbixHostStatus.Enabled)
        {
            Set(HostPlan.DisabledTag, "account disabled");
            status = ZabbixHostStatus.Disabled;
        }

        string group = HostPlan.GroupOf(computer, options);
        var update = new HostUpdate(host)
        {
            HostName = host.HostName == computer.Name ? null : computer.Name,
            Group = host.HostGroups?.Any(g => g.Name == group) == true ? null : group,
            Status = status,
            Tags = tags,
        };
        if (computer.DnsName is { Length: > 0 } dns
            && update.AgentInterface is { } agent
            && !string.Equals(agent.Dns, dns, StringComparison.OrdinalIgnoreCase))
        {
            update = update with { DnsName = dns };
        }
        return update is { HostName: null, DnsName: null, Group: null, Status: null, Tags.Count: 0 }
            ? null
            : update;

        void Set(string name, string? value)
        {
            if (HostPlan.Tag(host, name) != value)
                tags[name] = value;
        }
    }

    /// <summary>
    /// The change for a host whose computer is gone: it's disabled, never deleted, because deleting
    /// it deletes its history. <see langword="null"/> when it's disabled already, by the service or
    /// by an operator.
    /// </summary>
    public static HostUpdate? ForMissing(ZabbixHost host)
        => host.Status != ZabbixHostStatus.Enabled
            ? null
            : new HostUpdate(host)
            {
                Status = ZabbixHostStatus.Disabled,
                Tags = new Dictionary<string, string?>
                {
                    [HostPlan.DisabledTag] = "computer missing"
                },
            };

    /// <summary>The change in words, for the log.</summary>
    public string Describe()
    {
        string?[] changes =
        [
            HostName is null ? null : $"name {HostName}",
            DnsName is null ? null : $"DNS name {DnsName}",
            Group is null ? null : $"group {Group}",
            Status is null ? null : Status == ZabbixHostStatus.Enabled ? "enabled" : "disabled",
            .. Tags.Select(tag => tag.Value is null
                ? $"no tag {tag.Key}"
                : $"tag {tag.Key}={tag.Value}"),
        ];
        return string.Join(", ", changes.Where(change => change is not null));
    }
}
