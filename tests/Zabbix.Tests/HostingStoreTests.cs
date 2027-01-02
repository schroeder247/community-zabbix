// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Net;
using System.Threading.Channels;
using Community.Zabbix.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Tests;

/// <summary>
/// The stores a host builds: one per destination, from the host's own policy and services (its name, loggers, meter factory
/// and clock), whether the host builds the in-memory default or the caller supplies the backing through an agent's <c>UseStore</c> or a proxy's <c>AddStore</c>.
/// </summary>
public sealed class HostingStoreTests
{
    private static async Task<IHostedLifecycleService> StartingAsync(ServiceProvider provider)
    {
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();
        await hosted.StartingAsync(TestContext.Current.CancellationToken);
        return hosted;
    }

    private static async Task StoppedAsync(IHostedLifecycleService hosted)
    {
        await hosted.StopAsync(TestContext.Current.CancellationToken);
        await hosted.StoppedAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_agent_s_own_store_is_built_once_per_destination_from_the_agent_s_policy_and_the_host_s_services()
    {
        var built = new List<(ZabbixStorePolicy<ZabbixValue> Policy, TimeProvider Time, IMeterFactory? Meters)>();
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("edge")
            .AddServerActive(new DnsEndPoint("127.0.0.1", 10061)).AddServerActive(new DnsEndPoint("127.0.0.2", 10061))
            .Configure(o => { o.MaxItems = 7; o.FullMode = BoundedChannelFullMode.DropWrite; })
            .UseStore(context =>
            {
                built.Add((context.Policy, context.TimeProvider, context.MeterFactory));
                return new ZabbixMemoryStore<ZabbixValue>(context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory);
            });
        await using ServiceProvider provider = services.BuildValidated();

        IHostedLifecycleService hosted = await StartingAsync(provider);

        Assert.Equal(2, built.Count);
        Assert.Equal(2, built.Select(store => store.Policy.Name).Distinct().Count());            // a durable backing gets a table per destination
        Assert.All(built, store => Assert.Equal((7, BoundedChannelFullMode.DropWrite), (store.Policy.MaxItems, store.Policy.FullMode)));
        Assert.All(built, store => Assert.Same(provider.GetRequiredService<IMeterFactory>(), store.Meters));
        Assert.All(built, store => Assert.Same(provider.GetRequiredService<TimeProvider>(), store.Time));
        await StoppedAsync(hosted);
    }

    [Fact]
    public async Task One_store_handed_to_two_destinations_is_refused_at_start()
    {
        // Two send loops draining one store would each take a share of the values: every destination must get every value.
        await using var shared = new ZabbixMemoryStore<ZabbixValue>();
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10061)).AddServerActive(new DnsEndPoint("127.0.0.2", 10061)).UseStore(_ => shared);
        await using ServiceProvider provider = services.BuildValidated();
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => hosted.StartingAsync(TestContext.Current.CancellationToken));

        Assert.Contains("own store", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_later_use_of_a_store_replaces_an_earlier_one()
    {
        var built = new List<string>();
        static ZabbixStore<ZabbixValue> Memory(List<string> built, string which, ZabbixStorePolicy<ZabbixValue> policy, ILoggerFactory loggers, TimeProvider time, IMeterFactory? meters)
        {
            built.Add(which);
            return new ZabbixMemoryStore<ZabbixValue>(policy, loggers, time, meters);
        }
        await using ZabbixPushAgent replaced = ZabbixPushAgent.CreateBuilder("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10061))
            .UseStore(context => Memory(built, "first", context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory))
            .UseStore(context => Memory(built, "second", context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory))
            .Build();
        await using ZabbixPushAgent memory = ZabbixPushAgent.CreateBuilder("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10061))
            .UseStore(context => Memory(built, "dropped", context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory))
            .UseMemoryStore()
            .Build();

        await replaced.StartAsync(TestContext.Current.CancellationToken);
        await memory.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["second"], built);
        Assert.Null(memory.Options.Storage);
    }

    [Fact]
    public async Task The_entity_framework_store_is_one_table_per_destination_and_a_later_use_replaces_it()
    {
        string file = Path.Combine(Path.GetTempPath(), $"zbx-agent-store-{Guid.NewGuid():N}.db");
        try
        {
            await using (ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10061))
                .UseEntityFrameworkStore(db => db.UseSqlite($"Data Source={file};Pooling=False"))
                .Build())
            await using (ServiceProvider none = new ServiceCollection().BuildServiceProvider())
            await using (ZabbixStore<ZabbixValue> store = agent.Options.Storage!(new ZabbixStoreContext { Services = none, Policy = new ZabbixStorePolicy<ZabbixValue> { Name = "edge" }, LoggerFactory = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, TimeProvider = TimeProvider.System }))
            {
                Assert.StartsWith("zbx_store_edge_", Assert.IsType<ZabbixEntityFrameworkStore<ZabbixValue>>(store).Table, StringComparison.Ordinal);
            }

            using ZabbixPushAgent memory = ZabbixPushAgent.CreateBuilder("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10061))
                .UseEntityFrameworkStore(db => db.UseSqlite($"Data Source={file};Pooling=False"))
                .UseMemoryStore()
                .Build();
            Assert.Null(memory.Options.Storage);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task The_entity_framework_store_takes_its_database_from_the_components_container()
    {
        string file = Path.Combine(Path.GetTempPath(), $"zbx-agent-store-{Guid.NewGuid():N}.db");
        try
        {
            var services = new ServiceCollection();
            services.AddSingleton(new StoreDatabase($"Data Source={file};Pooling=False"));
            services.AddZabbixPushAgent("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10061))
                .UseEntityFrameworkStore((provider, db) => db.UseSqlite(provider.GetRequiredService<StoreDatabase>().ConnectionString));
            await using ServiceProvider provider = services.BuildServiceProvider();
            ZabbixPushAgentOptions options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<ZabbixPushAgentOptions>>().Get("edge");

            await using (ZabbixStore<ZabbixValue> store = options.Storage!(new ZabbixStoreContext { Services = provider, Policy = new ZabbixStorePolicy<ZabbixValue> { Name = "edge" }, LoggerFactory = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, TimeProvider = TimeProvider.System }))
                await store.WriteAsync(new ZabbixValue("edge", "app.ping", "1", DateTimeOffset.UnixEpoch), TestContext.Current.CancellationToken);
            await using (ZabbixEntityFrameworkStore<ZabbixValue> reopened = new(db => db.UseSqlite($"Data Source={file};Pooling=False"), new ZabbixStorePolicy<ZabbixValue> { Name = "edge" }))
            {
                reopened.Complete();
                Assert.Equal(["app.ping"], (await reopened.ToListAsync(TestContext.Current.CancellationToken)).Select(value => value.Key.ToString()));
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    private sealed record StoreDatabase(string ConnectionString);

    [Fact]
    public async Task An_agent_s_default_store_counts_on_the_host_s_meter_factory()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10061));
        await using ServiceProvider provider = services.BuildValidated();
        using var pending = new MetricCollector<long>(provider.GetRequiredService<IMeterFactory>(), ZabbixTelemetryNames.Store, "zabbix.store.pending");

        IHostedLifecycleService hosted = await StartingAsync(provider);
        pending.RecordObservableInstruments();

        Assert.Contains(pending.GetMeasurementSnapshot(), sample => (string?)sample.Tags["zabbix.store.name"] == "edge");
        await StoppedAsync(hosted);
    }

    [Fact]
    public async Task An_active_agent_s_store_counts_on_the_host_s_meter_factory()
    {
        var services = new ServiceCollection();
        services.AddZabbixActiveAgent("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10061));
        await using ServiceProvider provider = services.BuildValidated();
        using var pending = new MetricCollector<long>(provider.GetRequiredService<IMeterFactory>(), ZabbixTelemetryNames.Store, "zabbix.store.pending");

        IHostedLifecycleService hosted = await StartingAsync(provider);
        pending.RecordObservableInstruments();

        Assert.Contains(pending.GetMeasurementSnapshot(), sample => (string?)sample.Tags["zabbix.store.name"] == "edge");
        await StoppedAsync(hosted);
    }

    [Fact]
    public async Task A_proxy_s_own_store_gets_the_proxy_s_policy_and_the_host_s_services()
    {
        (ZabbixStorePolicy<ZabbixValue> Policy, TimeProvider Time, IMeterFactory? Meters)? built = null;
        var services = new ServiceCollection();
        services.AddZabbixPassiveProxy("proxy-01")
            .Listen(IPAddress.Loopback, 0)
            .AllowServer(System.Net.IPAddress.Loopback)
            .AllowPeer(System.Net.IPAddress.Loopback)
            .WithVersion("7.4.15")
            .Configure(o => o.MaxItems = 9)
            .UseStore(context =>
            {
                built = (context.Policy, context.TimeProvider, context.MeterFactory);
                return new ZabbixMemoryStore<ZabbixValue>(context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory);
            });
        await using ServiceProvider provider = services.BuildValidated();

        IHostedLifecycleService hosted = await StartingAsync(provider);

        Assert.NotNull(built);
        Assert.Equal(9, built.Value.Policy.MaxItems);
        Assert.NotNull(built.Value.Policy.Admit);                                                // the proxy's admission rule travels with it
        Assert.Equal("proxy-01", built.Value.Policy.Name);
        Assert.Same(provider.GetRequiredService<IMeterFactory>(), built.Value.Meters);
        await StoppedAsync(hosted);
    }
}
