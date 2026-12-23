// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// Which instruments reach an agent is Microsoft's metrics rules' decision, with the agent's name as the listener's:
/// <c>AddMeter</c> writes one, <c>EnableMetrics</c> and <c>DisableMetrics</c> write them in code, and a <c>Metrics</c>
/// section writes them in configuration. A rule that names no listener reaches every listener, the agents included.
/// </summary>
public sealed class MeterRuleTests
{
    private static string[] Listened(ZabbixMeterListener listener) => [.. listener.Instruments.Select(instrument => $"{instrument.Meter}/{instrument.Name}").Order(StringComparer.Ordinal)];

    private static ServiceProvider Agents(Action<IServiceCollection> compose, IConfiguration? configuration = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(MeterTesting.Clock());
        services.AddLogging(logging => logging.AddFakeLogging().SetMinimumLevel(LogLevel.Debug));
        services.AddMetrics(metrics =>
        {
            if (configuration is not null) metrics.AddConfiguration(configuration.GetSection("Metrics"));
        });
        compose(services);
        return MeterTesting.Started(services);
    }

    [Fact]
    public void Add_meter_enables_a_meter_for_its_own_agent_only()
    {
        string first = MeterTesting.UniqueMeter();
        string second = MeterTesting.UniqueMeter();
        using ServiceProvider provider = Agents(services =>
        {
            services.AddZabbixPushAgent("a").AddServerActive("zbx-1").Configure(o => o.HostName = "a").AddMeter(first);
            services.AddZabbixActiveAgent("b").AddServerActive("zbx-1").AddMeter(second);
        });
        using Meter one = new(first);
        using Meter other = new(second);

        one.CreateCounter<long>("app.sold");
        other.CreateCounter<long>("app.sold");

        Assert.Equal([$"{first}/app.sold"], Listened(provider.PushListener("a")));
        Assert.Equal([$"{second}/app.sold"], Listened(provider.ActiveListener("b")));
    }

    [Fact]
    public void Add_meter_takes_several_names_one_rule_each()
    {
        string first = MeterTesting.UniqueMeter();
        string second = MeterTesting.UniqueMeter();
        using ServiceProvider provider = Agents(services => services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-1").AddMeter(first, second));
        using Meter one = new(first);
        using Meter other = new(second);

        one.CreateCounter<long>("app.a");
        other.CreateCounter<long>("app.b");

        Assert.Equal(new[] { $"{first}/app.a", $"{second}/app.b" }.Order(StringComparer.Ordinal), Listened(provider.ActiveListener()));
    }

    [Fact]
    public void Enable_metrics_naming_the_agent_does_what_add_meter_does()
    {
        string name = MeterTesting.UniqueMeter();
        using ServiceProvider provider = Agents(services =>
        {
            services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-1");
            services.AddMetrics(metrics => metrics.EnableMetrics(name, "app.a", "web-01"));
        });
        using Meter meter = new(name);

        meter.CreateCounter<long>("app.a");
        meter.CreateCounter<long>("app.b");

        Assert.Equal([$"{name}/app.a"], Listened(provider.ActiveListener()));
    }

    [Fact]
    public void A_metrics_section_naming_the_agent_enables_its_meters()
    {
        string name = MeterTesting.UniqueMeter();
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [$"Metrics:web-01:EnabledMetrics:{name}"] = "true" }).Build();
        using ServiceProvider provider = Agents(services => services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-1"), configuration);
        using Meter meter = new(name);

        meter.CreateCounter<long>("app.a");

        Assert.Equal([$"{name}/app.a"], Listened(provider.ActiveListener()));
    }

    [Fact]
    public void A_rule_naming_no_listener_reaches_the_agent_unless_its_section_turns_its_default_off()
    {
        string name = MeterTesting.UniqueMeter();
        IConfiguration wide = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [$"Metrics:EnabledMetrics:{name}"] = "true" }).Build();
        IConfiguration kept = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"Metrics:EnabledMetrics:{name}"] = "true",
            ["Metrics:web-01:EnabledMetrics:Default"] = "false",
        }).Build();
        using ServiceProvider reached = Agents(services => services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-1"), wide);
        using ServiceProvider apart = Agents(services => services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-1"), kept);
        using Meter meter = new(name);

        meter.CreateCounter<long>("app.a");

        Assert.Equal([$"{name}/app.a"], Listened(reached.ActiveListener()));
        Assert.Empty(Listened(apart.ActiveListener()));
    }

    [Fact]
    public void Disable_metrics_for_one_instrument_wins_over_add_meter()
    {
        string name = MeterTesting.UniqueMeter();
        using ServiceProvider provider = Agents(services =>
        {
            services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-1").AddMeter(name);
            services.AddMetrics(metrics => metrics.DisableMetrics(name, "app.secret", "web-01"));
        });
        using Meter meter = new(name);

        meter.CreateCounter<long>("app.secret");
        meter.CreateCounter<long>("app.public");

        Assert.Equal([$"{name}/app.public"], Listened(provider.ActiveListener()));
    }

    [Fact]
    public void A_meter_name_enables_every_meter_it_prefixes_and_a_wildcard_stands_for_any_text()
    {
        // Microsoft's rules match a prefix, not a whole segment: Orders enables Orders.Archive and OrdersX alike.
        string name = MeterTesting.UniqueMeter();
        using ServiceProvider provider = Agents(services => services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-1").AddMeter(name, name.Replace("Meter.Tests.", "Wild.*.", StringComparison.Ordinal)));
        using Meter archive = new(name + ".Archive");
        using Meter suffixed = new(name + "X");
        using Meter wild = new(name.Replace("Meter.Tests.", "Wild.Card.", StringComparison.Ordinal));
        using Meter apart = new(name.Replace("Meter.Tests.", "Other.", StringComparison.Ordinal));

        archive.CreateCounter<long>("app.a");
        suffixed.CreateCounter<long>("app.b");
        wild.CreateCounter<long>("app.c");
        apart.CreateCounter<long>("app.d");

        Assert.Equal([$"{archive.Name}/app.a", $"{suffixed.Name}/app.b", $"{wild.Name}/app.c"], Listened(provider.ActiveListener()));
    }

    [Fact]
    public void A_meter_name_a_rule_can_t_hold_is_refused_where_it_is_passed()
    {
        ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder("web-01");

        Assert.Throws<ArgumentNullException>(() => builder.AddMeter((string)null!));
        Assert.Throws<ArgumentException>(() => builder.AddMeter(" "));
        Assert.Contains("more than one '*'", Assert.Throws<ArgumentException>(() => builder.AddMeter("My*.App*")).Message, StringComparison.Ordinal);
        Assert.Contains("at least one meter", Assert.Throws<ArgumentException>(() => builder.AddMeter(ReadOnlySpan<string>.Empty)).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => builder.AddMeter("MyApp", ""));
    }

    [Fact]
    public void A_rule_a_configuration_reload_removes_stops_the_instrument_s_keys()
    {
        string name = MeterTesting.UniqueMeter();
        IConfigurationRoot configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [$"Metrics:web-01:EnabledMetrics:{name}"] = "true" }).Build();
        using ServiceProvider provider = Agents(services => services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-1"), configuration);
        using Meter meter = new(name);
        meter.CreateCounter<long>("app.a").Add(1);
        Assert.Single(provider.ActiveListener().Instruments);

        configuration[$"Metrics:web-01:EnabledMetrics:{name}"] = "false";
        configuration.Reload();

        Assert.Empty(provider.ActiveListener().Instruments);
        Assert.Single(provider.Events(record => record.Id.Id == 3018));
    }

    [Fact]
    public void A_container_s_own_meters_reach_its_agent_and_a_built_agent_sees_an_application_s_only_through_use_meter_factory()
    {
        string name = MeterTesting.UniqueMeter();
        using ServiceProvider application = new ServiceCollection().AddMetrics().BuildServiceProvider();
        IMeterFactory meters = application.GetRequiredService<IMeterFactory>();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent shared = ZabbixActiveAgent.CreateBuilder("web-01").AddServerActive("127.0.0.1").UseTimeProvider(time).UseMeterFactory(meters).AddMeter(name).Build();
        using ZabbixActiveAgent apart = ZabbixActiveAgent.CreateBuilder("web-02").AddServerActive("127.0.0.1").UseTimeProvider(time).AddMeter(name).Build();

        using Meter local = meters.Create(name);
        local.CreateCounter<long>("app.local");

        Assert.Single(shared.Items.Meters!.Instruments);
        Assert.Empty(apart.Items.Meters!.Instruments);
    }
}
