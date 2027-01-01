// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// What the meter tests share: a meter name no other test uses (Microsoft's listeners see every meter of the process), a
/// container with an agent whose listener the rules feed, started as a host starts it, and an interval's values by key.
/// </summary>
internal static class MeterTesting
{
    /// <summary>A meter name of its own, so a test's rules match only the meters the test creates.</summary>
    public static string UniqueMeter() => "Meter.Tests." + Guid.NewGuid().ToString("N");

    /// <summary>
    /// A container with a push agent <paramref name="agent"/> for host <c>web-01</c> that listens to <paramref name="meter"/>,
    /// its subscriptions started (as a host's start or a builder's <c>Build</c> starts them), on <paramref name="time"/>.
    /// </summary>
    public static ServiceProvider Push(string meter, TimeProvider time, Action<ZabbixMeterOptions>? meters = null, Action<IServiceCollection>? services = null, string agent = "web-01")
    {
        var collection = new ServiceCollection();
        collection.AddSingleton(time);
        collection.AddLogging(logging => logging.AddFakeLogging().SetMinimumLevel(LogLevel.Debug));
        collection.AddMetrics();
        collection.AddZabbixPushAgent(agent).AddServerActive("zbx-1").Configure(o => o.HostName = "web-01").AddMeter(meter).ConfigureMeters(meters ?? (_ => { }));
        services?.Invoke(collection);
        return Started(collection);
    }

    /// <summary>A container with an active agent <paramref name="agent"/> that listens to <paramref name="meter"/>, its subscriptions started, on <paramref name="time"/>.</summary>
    public static ServiceProvider Active(string meter, TimeProvider time, Action<ZabbixMeterOptions>? meters = null, Action<IZabbixActiveAgentBuilder>? agentBuilder = null, string agent = "web-01")
    {
        var collection = new ServiceCollection();
        collection.AddSingleton(time);
        collection.AddLogging(logging => logging.AddFakeLogging().SetMinimumLevel(LogLevel.Debug));
        collection.AddMetrics();
        IZabbixActiveAgentBuilder builder = collection.AddZabbixActiveAgent(agent).AddServerActive("zbx-1").AddMeter(meter).ConfigureMeters(meters ?? (_ => { }));
        agentBuilder?.Invoke(builder);
        return Started(collection);
    }

    /// <summary>Builds the container and starts what a host starts first: options validation, and with it Microsoft's metrics subscriptions.</summary>
    public static ServiceProvider Started(IServiceCollection services)
    {
        ServiceProvider provider = services.BuildValidated();
        provider.GetRequiredService<IStartupValidator>().Validate();
        return provider;
    }

    /// <summary>The push agent's listener.</summary>
    public static ZabbixMeterListener PushListener(this IServiceProvider provider, string agent = "web-01")
        => provider.GetRequiredKeyedService<ZabbixMeterListener>(new ZabbixMetersKey(agent, ZabbixMeterRole.Push));

    /// <summary>The active agent's listener.</summary>
    public static ZabbixMeterListener ActiveListener(this IServiceProvider provider, string agent = "web-01")
        => provider.GetRequiredKeyedService<ZabbixMeterListener>(new ZabbixMetersKey(agent, ZabbixMeterRole.Answer));

    /// <summary>Closes an interval of a push agent's listener and returns what it sends, by key.</summary>
    public static Dictionary<string, string> Close(this ZabbixMeterListener listener, TimeProvider time)
        => listener.Collect(time.GetUtcNow()).Sends.ToDictionary(send => send.Key.ToString(), send => send.Value, StringComparer.Ordinal);

    /// <summary>The log records <paramref name="which"/> picks: <c>record =&gt; record.Id.Id == 3012</c>.</summary>
    public static FakeLogRecord[] Events(this IServiceProvider provider, Func<FakeLogRecord, bool> which)
        => [.. provider.GetFakeLogCollector().GetSnapshot().Where(which)];

    /// <summary>A fake clock that starts at a fixed time, so an interval's close is reproducible.</summary>
    public static FakeTimeProvider Clock() => new(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));
}
