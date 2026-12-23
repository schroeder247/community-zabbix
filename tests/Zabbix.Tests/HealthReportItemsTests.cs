// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;
using System.Text.Json;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// <c>AddHealthReports()</c> on an agent's builder: one publisher per container keeps the application's last health report,
/// the push agent sends each report as <c>dotnet.health.*</c> values, and the active and passive agents answer the keys from
/// the last report without running a check. A check's description and exception text never reach an item.
/// </summary>
public sealed class HealthReportItemsTests
{
    private const string Secret = "Server=db;Password=hunter2";

    [Fact]
    public async Task A_push_agent_sends_the_overall_status_and_each_check_s_status_once_a_period()
    {
        await using RecordingTrapper trapper = MockTrapper.Recording(1);
        IHost app = await LiveHosting.StartAsync(services =>
        {
            services.Configure<HealthCheckPublisherOptions>(options =>
            {
                options.Delay = TimeSpan.Zero;
                options.Period = TimeSpan.FromSeconds(1);
            });
            services.AddHealthChecks()
                .AddCheck("web", () => HealthCheckResult.Healthy())
                .AddCheck("db", () => HealthCheckResult.Unhealthy(Secret, new InvalidOperationException(Secret)));
            services.AddZabbixPushAgent("zbx").AddServerActive("127.0.0.1:" + trapper.Port).AddHealthReports()
                .Configure(o =>
                {
                    o.HostName = "web-01";
                    o.Send.FlushInterval = TimeSpan.FromMilliseconds(200);
                });
        });
        try
        {
            // The agent sends values as they come, so a flush can fall between a report's values: the test reads frames until
            // one report's every key has arrived.
            using var waited = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            waited.CancelAfter(TimeSpan.FromSeconds(30));
            string[] keys = ["dotnet.health.status", "dotnet.health.status[db]", "dotnet.health.status[web]", "dotnet.health.duration[db]", "dotnet.health.discovery"];
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var sent = new StringBuilder();
            while (!keys.All(values.ContainsKey))
            {
                byte[] frame = await trapper.All.ReadAsync(waited.Token);
                sent.Append(Encoding.UTF8.GetString(frame));
                foreach ((string key, string value) in Values(frame)) values[key] = value;
            }

            Assert.Equal("0", values["dotnet.health.status"]);
            Assert.Equal("0", values["dotnet.health.status[db]"]);
            Assert.Equal("2", values["dotnet.health.status[web]"]);
            Assert.True(values.ContainsKey("dotnet.health.duration[db]"));
            Assert.Contains("\"{#NAME}\":\"db\"", values["dotnet.health.discovery"], StringComparison.Ordinal);
            Assert.DoesNotContain("hunter2", sent.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    [Fact]
    public async Task An_active_agent_answers_from_the_last_report_without_running_a_check()
    {
        int runs = 0;
        await using ServiceProvider provider = Active(services => services.AddHealthChecks().AddCheck("db", () =>
        {
            Interlocked.Increment(ref runs);
            return HealthCheckResult.Unhealthy(Secret, new InvalidOperationException(Secret));
        }), agent => agent.AddHealthReports());
        ZabbixActiveAgent agent = provider.GetRequiredKeyedService<ZabbixActiveAgent>("web-01");

        await PublishAsync(provider);
        ZabbixAgentAnswer[] answers = [await AnswerAsync(agent, "dotnet.health.status"), await AnswerAsync(agent, "dotnet.health.status"), await AnswerAsync(agent, "dotnet.health.status[db]")];
        ZabbixAgentAnswer report = await AnswerAsync(agent, "dotnet.health.report");
        ZabbixAgentAnswer discovery = await AnswerAsync(agent, "dotnet.health.discovery");
        ZabbixAgentAnswer duration = await AnswerAsync(agent, "dotnet.health.duration[db]");

        Assert.Equal(1, runs);
        Assert.All(answers, answer => Assert.Equal("0", answer.Value));
        Assert.True(duration.IsSupported);
        Assert.NotNull(duration.Value);
        using JsonDocument json = JsonDocument.Parse(report.Value!);
        Assert.Equal(0, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(0, json.RootElement.GetProperty("entries").GetProperty("db").GetProperty("status").GetInt32());
        Assert.DoesNotContain("hunter2", report.Value!, StringComparison.Ordinal);
        Assert.Equal(ZabbixDiscovery.Create(["db"], name => [("{#NAME}", name), ("{#TAGS}", "")]).ToString(), discovery.Value);
    }

    [Fact]
    public async Task Before_the_first_report_a_key_is_not_supported_for_want_of_one()
    {
        await using ServiceProvider provider = Active(services => services.AddHealthChecks().AddCheck("db", () => HealthCheckResult.Healthy()), agent => agent.AddHealthReports());
        ZabbixActiveAgent agent = provider.GetRequiredKeyedService<ZabbixActiveAgent>("web-01");

        ZabbixAgentAnswer answer = await AnswerAsync(agent, "dotnet.health.status");

        Assert.False(answer.IsSupported);
        Assert.Contains("no health report yet", answer.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_predicate_chooses_the_checks_the_items_show_and_the_overall_status_stays_the_report_s()
    {
        await using ServiceProvider provider = Active(
            services => services.AddHealthChecks().AddCheck("db", () => HealthCheckResult.Unhealthy(), tags: ["internal"]).AddCheck("web", () => HealthCheckResult.Degraded(), tags: ["public"]),
            agent => agent.AddHealthReports(registration => registration.Tags.Contains("public")));
        ZabbixActiveAgent agent = provider.GetRequiredKeyedService<ZabbixActiveAgent>("web-01");

        await PublishAsync(provider);

        Assert.Equal("0", (await AnswerAsync(agent, "dotnet.health.status")).Value);
        Assert.Equal("1", (await AnswerAsync(agent, "dotnet.health.status[web]")).Value);
        Assert.False((await AnswerAsync(agent, "dotnet.health.status[db]")).IsSupported);
        Assert.Equal(ZabbixDiscovery.Create(["web"], name => [("{#NAME}", name), ("{#TAGS}", "public")]).ToString(), (await AnswerAsync(agent, "dotnet.health.discovery")).Value);
    }

    [Fact]
    public async Task A_passive_agent_answers_the_same_keys_from_the_same_report()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddHealthChecks().AddCheck("db", () => HealthCheckResult.Degraded());
        services.AddZabbixPassiveAgent("web-01").AllowPeer(System.Net.IPAddress.Loopback).AddHealthReports();
        await using ServiceProvider provider = services.BuildValidated();
        ZabbixPassiveAgent agent = provider.GetRequiredKeyedService<ZabbixPassiveAgent>("web-01");

        await PublishAsync(provider);
        ZabbixAgentAnswer answer = await agent.Items.AnswerAsync(ZabbixItemKey.Parse("dotnet.health.status[db]"), TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal("1", answer.Value);
    }

    [Fact]
    public void Every_agent_in_a_container_shares_one_publisher()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddZabbixActiveAgent("a").AddServerActive("zbx-1").AddHealthReports();
        services.AddZabbixActiveAgent("b").AddServerActive("zbx-1").AddHealthReports();
        services.AddZabbixPushAgent("c").AddServerActive("zbx-1").Configure(o => o.HostName = "web-01").AddHealthReports();
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Single(provider.GetServices<IHealthCheckPublisher>().OfType<ZabbixHealthReportPublisher>());
    }

    private static ServiceProvider Active(Action<IServiceCollection> checks, Action<IZabbixActiveAgentBuilder> verb)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        checks(services);
        verb(services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-1"));
        return services.BuildValidated();
    }

    // What the host's publisher service does once a period: run the checks and hand the report to every publisher.
    private static async Task PublishAsync(IServiceProvider provider)
    {
        HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);
        foreach (IHealthCheckPublisher publisher in provider.GetServices<IHealthCheckPublisher>())
            await publisher.PublishAsync(report, TestContext.Current.CancellationToken);
    }

    private static ValueTask<ZabbixAgentAnswer> AnswerAsync(ZabbixActiveAgent agent, string key)
        => agent.Items.AnswerAsync(ZabbixItemKey.Parse(key), TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

    // The values of an agent data or sender data frame, by key.
    private static Dictionary<string, string> Values(byte[] frame)
    {
        using JsonDocument json = JsonDocument.Parse(frame);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonElement value in json.RootElement.GetProperty("data").EnumerateArray())
            values[value.GetProperty("key").GetString()!] = value.GetProperty("value").GetString()!;     // a later report's value wins
        return values;
    }
}
