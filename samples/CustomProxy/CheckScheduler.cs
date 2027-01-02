// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Threading.Channels;
using Community.Zabbix;
using Community.Zabbix.Proxy;

namespace CustomProxy;

/// <summary>
/// The proxy's own checks, as Zabbix's proxy runs an external check. Every second, each External
/// check item of an enabled host the proxy monitors, whose key the table answers, is checked when
/// its interval says it's due: an item new to the configuration at once, then on its interval; an
/// item whose interval never falls due is never checked. A tick starts its checks and doesn't wait
/// for them, so a slow site holds up only its own items: an item whose last check still runs is
/// checked at a later tick. The answer goes to the proxy's store, which keeps it, numbers it and
/// uploads it; a key that isn't supported goes up as not supported, with its reason.
/// </summary>
/// <param name="configuration">The proxy's configuration now: <c>() =&gt;
/// proxy.Configuration</c>.</param>
/// <param name="table">What answers the keys.</param>
/// <param name="store">Where the values go: <c>proxy.Store</c>.</param>
/// <param name="time">The clock the schedule runs on.</param>
/// <param name="zone">The zone a flexible or scheduling interval is read in: the proxy's local
/// time.</param>
/// <param name="onChecked">Told each value as it goes to the store, for a caller that shows what
/// the proxy does.</param>
internal sealed class CheckScheduler(
    Func<ZabbixProxyConfiguration> configuration,
    ZabbixItemDictionary table,
    ChannelWriter<ZabbixValue> store,
    TimeProvider time,
    TimeZoneInfo zone,
    Action<ZabbixValue>? onChecked = null)
{
    private readonly Dictionary<ZabbixItemId, DateTimeOffset> _due = [];
    private readonly Dictionary<ZabbixItemId, Task> _running = [];

    /// <summary>The deadline of an item that names none, Zabbix's default.</summary>
    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Starts what's due, every second, until <paramref name="cancellationToken"/> is cancelled;
    /// the checks still running then end with it.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var tick = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        try
        {
            do
            {
                StartDue(cancellationToken);
            }
            while (await tick.WaitForNextTickAsync(cancellationToken));
        }
        finally
        {
            await Task.WhenAll(_running.Values)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// Checks every item due now, and says how many it checked: what a tick starts, awaited.
    /// </summary>
    public async Task<int> CheckDueAsync(CancellationToken cancellationToken)
    {
        List<Task> checks = StartDue(cancellationToken);
        await Task.WhenAll(checks);
        return checks.Count;
    }

    // Starts a check of every item due now whose last check has ended.
    private List<Task> StartDue(CancellationToken cancellationToken)
    {
        ZabbixProxyConfiguration config = configuration();
        DateTimeOffset now = time.GetUtcNow();
        List<Task> checks = [];
        foreach (ZabbixProxyConfigurationItem item in config.Items.Values)
        {
            if (item.Type != ZabbixItemType.External || item.Status != ZabbixItemStatus.Active)
                continue;
            if (!config.Hosts.TryGetValue(item.HostId, out ZabbixProxyConfigurationHost? host)
                || host.Status != ZabbixHostStatus.Enabled)
            {
                continue;
            }
            if (!ZabbixItemKey.TryParse(item.Key, out ZabbixItemKey written)
                || !table.ContainsKey(written.Name))
            {
                continue;
            }
            if (_due.TryGetValue(item.ItemId, out DateTimeOffset due) && due > now)
                continue;
            if (_running.TryGetValue(item.ItemId, out Task? last) && !last.IsCompleted)
                continue;
            DateTimeOffset? next = Next(
                item,
                config.ResolveMacros(item.Delay.ToString(), host),
                now);
            _due[item.ItemId] = next ?? DateTimeOffset.MaxValue;
            if (next is null)
                continue;
            Task check = CheckAsync(
                host.HostName,
                item,
                config.ResolveKey(item),
                cancellationToken);
            _running[item.ItemId] = check;
            checks.Add(check);
        }

        foreach (ZabbixItemId gone in _due.Keys
            .Where(itemId => !config.Items.ContainsKey(itemId))
            .ToList())
        {
            _due.Remove(gone);
        }
        foreach (ZabbixItemId ended in _running
            .Where(entry => entry.Value.IsCompleted)
            .Select(entry => entry.Key)
            .ToList())
        {
            _running.Remove(ended);
        }
        return checks;
    }

    // Each item on its own interval, phased by its id as an agent phases an active check. An
    // interval that never falls due, or that isn't one Zabbix reads, such as one with an undefined
    // user macro, has no next check, and the item is never checked.
    private DateTimeOffset? Next(
        ZabbixProxyConfigurationItem item,
        string delay,
        DateTimeOffset now)
    {
        try
        {
            return ZabbixInterval.Parse(delay).GetNextCheck(
                now,
                zone,
                unchecked((long)item.ItemId.Value));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async Task CheckAsync(
        string host,
        ZabbixProxyConfigurationItem item,
        ZabbixItemKey key,
        CancellationToken cancellationToken)
    {
        TimeSpan timeout = item.Timeout?.Length is { } length && length > TimeSpan.Zero
            ? length
            : DefaultTimeout;
        ZabbixAgentAnswer answer = await table.AnswerAsync(key, timeout, cancellationToken);
        ZabbixValue value = answer.IsSupported
            ? new ZabbixValue(host, item.Key, answer.Value ?? string.Empty, time.GetUtcNow())
            : new ZabbixValue(
                host,
                item.Key,
                answer.Error ?? string.Empty,
                time.GetUtcNow())
            {
                IsSupported = false
            };
        await store.WriteAsync(value, cancellationToken);
        onChecked?.Invoke(value);
    }
}
