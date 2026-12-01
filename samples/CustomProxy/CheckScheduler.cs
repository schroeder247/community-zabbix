// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Threading.Channels;
using Community.Zabbix;
using Community.Zabbix.Proxy;

namespace CustomProxy;

/// <summary>
/// The proxy's own checks, as Zabbix's proxy runs an external check. Every second, each External check item of an enabled
/// host the proxy monitors, whose key the table answers, is checked when its interval says it's due: an item new to the
/// configuration at once, then on its interval; an item whose interval never falls due is never checked. The answer goes
/// to the proxy's store, which keeps it, numbers it and uploads it; a key that isn't supported goes up as not supported,
/// with its reason.
/// </summary>
/// <param name="configuration">The proxy's configuration now: <c>() =&gt; proxy.Configuration</c>.</param>
/// <param name="table">What answers the keys.</param>
/// <param name="store">Where the values go: <c>proxy.Store</c>.</param>
/// <param name="time">The clock the schedule runs on.</param>
/// <param name="zone">The zone a flexible or scheduling interval is read in: the proxy's local time.</param>
internal sealed class CheckScheduler(Func<ZabbixProxyConfiguration> configuration, ZabbixItemDictionary table, ChannelWriter<ZabbixValue> store, TimeProvider time, TimeZoneInfo zone)
{
    private readonly Dictionary<ulong, DateTimeOffset> _due = [];

    /// <summary>The deadline of an item that names none, Zabbix's default.</summary>
    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(3);

    /// <summary>Checks what's due, every second, until <paramref name="cancellationToken"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var tick = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        do
        {
            await CheckDueAsync(cancellationToken);
        }
        while (await tick.WaitForNextTickAsync(cancellationToken));
    }

    /// <summary>Checks every item due now, and says how many it checked.</summary>
    public async Task<int> CheckDueAsync(CancellationToken cancellationToken)
    {
        ZabbixProxyConfiguration config = configuration();
        DateTimeOffset now = time.GetUtcNow();
        List<Task> checks = [];
        foreach (ZabbixProxyConfigurationItem item in config.Items.Values)
        {
            if (item.Type != ZabbixItemType.External || item.Status != ZabbixItemStatus.Active) continue;
            if (!config.Hosts.TryGetValue(item.HostId, out ZabbixProxyConfigurationHost? host) || host.Status != ZabbixHostStatus.Enabled) continue;
            if (!ZabbixItemKey.TryParse(item.Key, out ZabbixItemKey key) || !table.ContainsKey(key.Name)) continue;
            if (_due.TryGetValue(item.ItemId, out DateTimeOffset due) && due > now) continue;
            DateTimeOffset? next = Next(item, now);
            _due[item.ItemId] = next ?? DateTimeOffset.MaxValue;
            if (next is not null) checks.Add(CheckAsync(host.HostName, item, key, cancellationToken));
        }

        foreach (ulong gone in _due.Keys.Where(itemId => !config.Items.ContainsKey(itemId)).ToList()) _due.Remove(gone);
        await Task.WhenAll(checks);
        return checks.Count;
    }

    // Each item on its own interval, phased by its id as an agent phases an active check. An interval that never falls
    // due, or that an agent can't schedule (one with a user macro), has no next check, and the item is never checked.
    private DateTimeOffset? Next(ZabbixProxyConfigurationItem item, DateTimeOffset now)
    {
        try
        {
            return item.Delay.GetNextCheck(now, zone, unchecked((long)item.ItemId));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async Task CheckAsync(string host, ZabbixProxyConfigurationItem item, ZabbixItemKey key, CancellationToken cancellationToken)
    {
        TimeSpan timeout = item.Timeout?.Length is { } length && length > TimeSpan.Zero ? length : DefaultTimeout;
        ZabbixAgentAnswer answer = await table.AnswerAsync(key, timeout, cancellationToken);
        ZabbixValue value = answer.IsSupported
            ? new ZabbixValue(host, item.Key, answer.Value ?? string.Empty, time.GetUtcNow())
            : new ZabbixValue(host, item.Key, answer.Error ?? string.Empty, time.GetUtcNow()) { IsSupported = false };
        await store.WriteAsync(value, cancellationToken);
    }
}
