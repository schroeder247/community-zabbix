// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Reflection;
using Community.Zabbix.DotNet;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// <c>AddDotNetApplications</c> and <c>ConfigureDotNetApplications</c> on any agent that answers keys: the seven keys in the
/// active and the passive agent's tables, one provider however often the verb is called, names that add up, a section that
/// binds every setting, each validation rule failing the build, the runtime's limits reaching a session's arguments, an
/// agent the application constructed, and the trimming attributes on the verbs.
/// </summary>
public sealed class DotNetRegistrationTests
{
    private static readonly string[] Keys = ["dotnet.app.discovery", "dotnet.app.get", "dotnet.app.info", "dotnet.app.metrics", "dotnet.app.running", "dotnet.metric", "dotnet.metric.discovery"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_active_and_the_passive_agent_answer_the_seven_keys_and_share_one_provider()
    {
        var services = new ServiceCollection();
        services.AddZabbixActiveAgent("web-01").AddServerActive("127.0.0.1").AddDotNetApplications();
        services.AddZabbixPassiveAgent("web-01").AllowPeer(IPAddress.Loopback).AddDotNetApplications();
        await using ServiceProvider provider = services.BuildValidated();

        ZabbixActiveAgent active = provider.GetRequiredKeyedService<ZabbixActiveAgent>("web-01");
        ZabbixPassiveAgent passive = provider.GetRequiredKeyedService<ZabbixPassiveAgent>("web-01");

        Assert.All(Keys, key => Assert.True(active.Items.ContainsKey(key) && passive.Items.ContainsKey(key), key));
        Assert.IsType<ZabbixDotNetApplicationItems>(Assert.Single(provider.GetKeyedServices<ZabbixItemProvider>(new ZabbixItemsKey("web-01"))));
    }

    [Fact]
    public void Calling_the_verb_again_adds_no_second_provider_and_names_add_up()
    {
        var agent = new Agent();

        agent.AddDotNetApplications("orders-*").AddDotNetApplications().AddDotNetApplications("billing", "SHIPPING");
        using ServiceProvider provider = agent.Services.BuildValidated();

        Assert.Single(provider.GetKeyedServices<ZabbixItemProvider>(new ZabbixItemsKey(agent.Name)));
        Assert.Equal(["orders-*", "billing", "SHIPPING"], provider.GetRequiredService<IOptionsMonitor<ZabbixDotNetApplicationOptions>>().Get(agent.Name).Applications);
    }

    [Fact]
    public void A_configuration_section_binds_every_setting_the_meters_options_included()
    {
        IConfiguration section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Applications:0"] = "orders-*",
            ["Applications:1"] = "billing",
            ["MaxApplications"] = "7",
            ["MaxHistograms"] = "200",
            ["MaxTimeSeries"] = "5000",
            ["IncludeDefaultMeters"] = "false",
            ["MeterNames:0"] = "Orders",
            ["Meters:Interval"] = "00:00:30",
            ["Meters:MaxSeriesPerInstrument"] = "25",
            ["Meters:HistogramStatistics"] = "Percentile95, Count",
            ["Meters:Instruments:orders.placed:Tags:0"] = "region",
            ["IncludeCommandLine"] = "true",
        }).Build();
        var agent = new Agent();

        agent.AddDotNetApplications(section);
        using ServiceProvider provider = agent.Services.BuildValidated();
        ZabbixDotNetApplicationOptions options = provider.GetRequiredService<IOptionsMonitor<ZabbixDotNetApplicationOptions>>().Get(agent.Name);

        Assert.Equal(["orders-*", "billing"], options.Applications);
        Assert.Equal((7, false, true), (options.MaxApplications, options.IncludeDefaultMeters, options.IncludeCommandLine));
        Assert.Equal((200, 5000), (options.MaxHistograms, options.MaxTimeSeries));
        Assert.Equal(["Orders"], options.MeterNames);
        Assert.Equal((TimeSpan.FromSeconds(30), 25), (options.Meters.Interval, options.Meters.MaxSeriesPerInstrument));
        Assert.Equal(ZabbixHistogramStatistics.Percentile95 | ZabbixHistogramStatistics.Count, options.Meters.HistogramStatistics);
        Assert.Equal(["region"], options.Meters.Instruments["ORDERS.PLACED"].Tags);
    }

    [Fact]
    public void Without_a_section_the_interval_is_ten_seconds_and_the_meters_options_are_the_agents_defaults_otherwise()
    {
        var options = new ZabbixDotNetApplicationOptions();

        Assert.Equal((TimeSpan.FromSeconds(10), 100, 50, true), (options.Meters.Interval, options.Meters.MaxSeriesPerInstrument, options.MaxApplications, options.IncludeDefaultMeters));
        Assert.Equal((20, 1000), (options.MaxHistograms, options.MaxTimeSeries));
        Assert.Equal(ZabbixHistogramStatistics.Summary | ZabbixHistogramStatistics.Percentiles, options.Meters.HistogramStatistics);
    }

    [Theory]
    [InlineData("interval of half a second", "Meters.Interval is whole seconds")]
    [InlineData("no interval", "Interval must be more than zero")]
    [InlineData("an empty application", "Applications names an empty application")]
    [InlineData("an application with two stars", "holds more than one '*'")]
    [InlineData("an empty meter", "MeterNames names an empty meter")]
    [InlineData("a star inside a meter", "holds a '*' before its end")]
    [InlineData("a comma in a meter", "split or quote the runtime's list of meters")]
    [InlineData("a semicolon in a meter", "split or quote the runtime's list of meters")]
    [InlineData("a backslash in a meter", "split or quote the runtime's list of meters")]
    [InlineData("a quote in a meter", "split or quote the runtime's list of meters")]
    [InlineData("a line break in a meter", "split or quote the runtime's list of meters")]
    [InlineData("no applications at all", "MaxApplications")]
    [InlineData("a thousand and one applications", "MaxApplications")]
    [InlineData("no histogram series", "MaxHistograms")]
    [InlineData("a thousand and one histogram series", "MaxHistograms")]
    [InlineData("no time series", "MaxTimeSeries")]
    [InlineData("a hundred thousand and one time series", "MaxTimeSeries")]
    [InlineData("more histogram series than series", "MaxHistograms (50) is more than MaxTimeSeries (40)")]
    [InlineData("no series", "MaxSeriesPerInstrument")]
    [InlineData("a tag named twice", "names a tag twice")]
    public void Each_rule_of_the_options_fails_the_build_naming_it(string mistake, string message)
    {
        ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder("web-01").AddServerActive("127.0.0.1").AddDotNetApplications().ConfigureDotNetApplications(options =>
        {
            switch (mistake)
            {
                case "interval of half a second": options.Meters.Interval = TimeSpan.FromSeconds(10.5); break;
                case "no interval": options.Meters.Interval = TimeSpan.Zero; break;
                case "an empty application": options.Applications.Add(" "); break;
                case "an application with two stars": options.Applications.Add("a*b*"); break;
                case "an empty meter": options.MeterNames.Add(string.Empty); break;
                case "a star inside a meter": options.MeterNames.Add("Or*ders"); break;
                case "a comma in a meter": options.MeterNames.Add("Orders,Billing"); break;
                case "a semicolon in a meter": options.MeterNames.Add("Orders;x"); break;
                case "a backslash in a meter": options.MeterNames.Add("Orders\\orders.placed"); break;
                case "a quote in a meter": options.MeterNames.Add("Orders\""); break;
                case "a line break in a meter": options.MeterNames.Add("Orders\nBilling"); break;
                case "no applications at all": options.MaxApplications = 0; break;
                case "a thousand and one applications": options.MaxApplications = 1001; break;
                case "no histogram series": options.MaxHistograms = 0; break;
                case "a thousand and one histogram series": options.MaxHistograms = 1001; break;
                case "no time series": options.MaxTimeSeries = 0; break;
                case "a hundred thousand and one time series": options.MaxTimeSeries = 100_001; break;
                case "more histogram series than series": (options.MaxHistograms, options.MaxTimeSeries) = (50, 40); break;
                case "no series": options.Meters.MaxSeriesPerInstrument = 0; break;
                case "a tag named twice": options.Meters.Instruments["orders.placed"] = new ZabbixInstrumentOptions { Tags = { "a", "a" } }; break;
            }
        });

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => builder.Build());

        Assert.Contains(message, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_runtime_s_limits_are_the_options_and_reach_the_session_s_arguments()
    {
        ZabbixDotNetSessionPlan defaults = ZabbixDotNetSessionPlan.For(8, DotNetTesting.Settings(), countersForced: false);
        ZabbixDotNetSessionPlan raised = ZabbixDotNetSessionPlan.For(8, DotNetTesting.Settings(options => (options.MaxHistograms, options.MaxTimeSeries) = (200, 5000)), countersForced: false);

        static (string, string) Limits(ZabbixDotNetSessionPlan plan)
        {
            IReadOnlyDictionary<string, string> arguments = plan.Providers.Single(provider => provider.Name == ZabbixDotNetMeterEvents.MetricsProvider).Arguments;
            return (arguments["MaxHistograms"], arguments["MaxTimeSeries"]);
        }
        Assert.Equal(("20", "1000"), Limits(defaults));
        Assert.Equal(("200", "5000"), Limits(raised));
    }

    [Fact]
    public async Task An_agent_the_application_constructed_takes_the_keys_through_its_items_and_answers_for_its_own_process()
    {
        await using var agent = new ZabbixActiveAgent(new ZabbixActiveAgentOptions { HostName = "web-01", ServerActive = "127.0.0.1" });

        agent.Items.Register(items => items.AddDotNetApplications());
        ZabbixAgentAnswer info = await agent.Items.AnswerAsync(ZabbixItemKey.Parse("dotnet.app.info"), TimeSpan.FromSeconds(10), Ct);

        Assert.All(Keys, key => Assert.True(agent.Items.ContainsKey(key), key));
        Assert.Contains("\"source\":\"in-process\"", info.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void The_verbs_refuse_what_names_no_application_and_what_is_null()
    {
        var agent = new Agent();

        Assert.Throws<ArgumentException>(() => agent.AddDotNetApplications(ReadOnlySpan<string>.Empty));
        Assert.Throws<ArgumentException>(() => agent.AddDotNetApplications("ok", ""));
        Assert.Throws<ArgumentException>(() => agent.AddDotNetApplications("a*b*"));
        Assert.Throws<ArgumentNullException>(() => agent.AddDotNetApplications("ok", null!));
        Assert.Throws<ArgumentNullException>(() => agent.AddDotNetApplications((IConfiguration)null!));
        Assert.Throws<ArgumentNullException>(() => agent.ConfigureDotNetApplications(null!));
        Assert.Empty(agent.Services);
    }

    [Fact]
    public void The_verbs_that_add_the_package_carry_the_trimming_attributes_and_configure_doesn_t()
    {
        List<MethodInfo> verbs = [.. typeof(ZabbixDotNetApplicationBuilderExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static)];

        Assert.Equal(3, verbs.Count(verb => verb.Name == "AddDotNetApplications"));
        Assert.All(verbs.Where(verb => verb.Name == "AddDotNetApplications"), verb =>
        {
            Assert.NotNull(verb.GetCustomAttribute<RequiresUnreferencedCodeAttribute>());
            Assert.NotNull(verb.GetCustomAttribute<RequiresDynamicCodeAttribute>());
        });
        Assert.Null(verbs.Single(verb => verb.Name == "ConfigureDotNetApplications").GetCustomAttribute<RequiresUnreferencedCodeAttribute>());
    }

    private sealed class Agent : IZabbixItemsBuilder
    {
        public string Name => "web-01";

        public IServiceCollection Services { get; } = new ServiceCollection();
    }
}
