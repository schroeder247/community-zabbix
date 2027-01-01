// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// An agent's health is the host's health-check concept: store depth against the cap, what the send loop holds, the age
/// of the last delivery (or of the start, when nothing was ever delivered), the last rejection, and a faulting loop.
/// </summary>
public sealed class HealthCheckTests
{
    private static readonly HealthCheckContext Context = new();

    [Fact]
    public async Task Healthy_then_degraded_as_the_store_fills_then_unhealthy_when_nothing_leaves()
    {
        var time = new FakeTimeProvider();
        var status = new ZabbixComponentStatus("edge");
        await using var store = new ZabbixMemoryStore<ZabbixValue>(new ZabbixStorePolicy<ZabbixValue> { MaxItems = 10 });
        status.Attach(store);
        status.Started(time.GetUtcNow());
        var check = new ZabbixComponentHealthCheck(status, time) { StaleAfter = TimeSpan.FromMinutes(1) };

        status.Report(new ZabbixSendProgress(ZabbixSendOutcome.Delivered, 5, time.GetUtcNow()));
        HealthCheckResult healthy = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);
        for (int i = 0; i < 9; i++) store.TryWrite(new ZabbixValue("h", "k", "1", time.GetUtcNow()));
        HealthCheckResult degraded = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromMinutes(2));
        HealthCheckResult unhealthy = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Healthy, healthy.Status);
        Assert.Equal(HealthStatus.Degraded, degraded.Status);
        Assert.Equal(HealthStatus.Unhealthy, unhealthy.Status);
        Assert.Equal(9, unhealthy.Data["stored"]);
    }

    [Fact]
    public async Task The_status_names_the_store_cap_with_the_policy_word_MaxItems()
    {
        var status = new ZabbixComponentStatus("edge");
        await using var store = new ZabbixMemoryStore<ZabbixValue>(new ZabbixStorePolicy<ZabbixValue> { MaxItems = 10 });
        status.Attach(store);
        var check = new ZabbixComponentHealthCheck(status, new FakeTimeProvider());

        HealthCheckResult result = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);

        Assert.Equal(10, status.MaxItems);
        Assert.Equal(10, result.Data["maxItems"]);
        Assert.DoesNotContain(typeof(ZabbixComponentStatus).GetProperties(), property => property.Name.EndsWith("Capacity", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_agent_that_never_delivered_is_degraded_after_the_grace_from_its_start()
    {
        // An agent that has delivered nothing must not stay Healthy for ever.
        var time = new FakeTimeProvider();
        var status = new ZabbixComponentStatus("edge");
        status.Started(time.GetUtcNow());
        var check = new ZabbixComponentHealthCheck(status, time) { StaleAfter = TimeSpan.FromMinutes(5) };

        HealthCheckResult starting = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromMinutes(6));
        HealthCheckResult silent = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Healthy, starting.Status);
        Assert.Equal(HealthStatus.Degraded, silent.Status);
    }

    [Fact]
    public async Task Values_the_send_loop_holds_count_as_waiting_so_an_hour_of_holding_is_unhealthy()
    {
        // 50 values held for an hour by a loop retrying against a dead server must not report Healthy.
        var time = new FakeTimeProvider();
        var status = new ZabbixComponentStatus("edge");
        status.Started(time.GetUtcNow());
        var check = new ZabbixComponentHealthCheck(status, time);

        status.Report(new ZabbixSendProgress(ZabbixSendOutcome.Retried, 50, time.GetUtcNow()));
        HealthCheckResult retrying = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromHours(1));
        HealthCheckResult stale = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, retrying.Status);
        Assert.Equal(HealthStatus.Unhealthy, stale.Status);
        Assert.Equal(50, stale.Data["held"]);
    }

    [Fact]
    public async Task A_rejection_does_not_count_as_a_delivery_and_shows_as_degraded()
    {
        // A rejected batch does not move LastDelivered: otherwise an agent whose every batch is refused would stay Healthy.
        var time = new FakeTimeProvider();
        var status = new ZabbixComponentStatus("edge");
        status.Started(time.GetUtcNow());
        var check = new ZabbixComponentHealthCheck(status, time);
        DateTimeOffset delivered = time.GetUtcNow();
        status.Report(new ZabbixSendProgress(ZabbixSendOutcome.Delivered, 1, delivered));
        time.Advance(TimeSpan.FromSeconds(10));

        status.Report(new ZabbixSendProgress(ZabbixSendOutcome.Rejected, 3, time.GetUtcNow()));
        HealthCheckResult result = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);

        Assert.Equal(delivered, status.LastDelivered);
        Assert.Equal(3, status.RejectedCount);
        Assert.Equal(HealthStatus.Degraded, result.Status);
    }

    [Fact]
    public async Task An_agent_health_report_omits_a_nested_peer_refusal()
    {
        var status = new ZabbixComponentStatus("edge");
        var check = new ZabbixComponentHealthCheck(status, new FakeTimeProvider());
        status.Faulted("refresh", new InvalidOperationException("private-marker", new ZabbixApiException(-32602, "Invalid params.", "private-marker", "item.get")));
        HealthCheckResult result = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.DoesNotContain("private-marker", result.Description, StringComparison.Ordinal);
        Assert.Null(result.Exception);
    }

    [Fact]
    public async Task A_faulting_loop_makes_the_agent_unhealthy_until_its_next_good_pass()
    {
        var status = new ZabbixComponentStatus("edge");
        var check = new ZabbixComponentHealthCheck(status, new FakeTimeProvider());

        status.Faulted("refresh", new InvalidOperationException("a defect"));
        HealthCheckResult faulting = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);
        status.Recovered("refresh");
        HealthCheckResult recovered = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Unhealthy, faulting.Status);
        Assert.IsType<InvalidOperationException>(faulting.Exception);
        Assert.Equal(HealthStatus.Healthy, recovered.Status);
    }

    [Fact]
    public async Task A_push_agent_s_check_is_added_to_the_health_checks_by_its_name_with_its_thresholds()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10051));
        services.AddHealthChecks().AddZabbixPushAgent("edge", configure: o => o.StaleAfter = TimeSpan.FromSeconds(30));
        using ServiceProvider provider = services.BuildValidated();

        HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);

        HealthReportEntry entry = report.Entries["zabbix-push-agent-edge"];
        Assert.Equal(HealthStatus.Healthy, entry.Status);
        Assert.Equal(["agent", "zabbix"], entry.Tags.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_active_agent_s_check_is_added_to_the_health_checks_by_its_name()
    {
        var services = new ServiceCollection();
        services.AddZabbixActiveAgent("edge").AddServerActive(new DnsEndPoint("127.0.0.1", 10051));
        services.AddHealthChecks().AddZabbixActiveAgent("edge");
        using ServiceProvider provider = services.BuildValidated();

        HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Healthy, report.Entries["zabbix-active-agent-edge"].Status);
    }

    [Fact]
    public async Task A_passive_agent_s_check_is_degraded_before_it_starts_healthy_while_it_listens_and_unhealthy_after()
    {
        var services = new ServiceCollection();
        services.AddZabbixPassiveAgent("edge").AllowPeer(IPAddress.Loopback).Configure(o => { o.Address = "127.0.0.1"; o.Port = 0; });
        services.AddHealthChecks().AddZabbixPassiveAgent("edge");
        using ServiceProvider provider = services.BuildValidated();
        HealthCheckService checks = provider.GetRequiredService<HealthCheckService>();
        ZabbixPassiveAgent agent = provider.GetRequiredKeyedService<ZabbixPassiveAgent>("edge");

        HealthReportEntry before = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-passive-agent-edge"];
        await agent.StartAsync(TestContext.Current.CancellationToken);
        HealthReportEntry listening = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-passive-agent-edge"];
        await agent.StopAsync(TestContext.Current.CancellationToken);
        HealthReportEntry stopped = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-passive-agent-edge"];

        Assert.Equal((HealthStatus.Degraded, HealthStatus.Healthy, HealthStatus.Unhealthy), (before.Status, listening.Status, stopped.Status));
        Assert.Equal(["agent", "zabbix"], listening.Tags.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_active_proxy_s_check_reads_its_upload_state()
    {
        var services = new ServiceCollection();
        services.AddZabbixActiveProxy("proxy-01").WithServer("127.0.0.1:10051").AllowPeer(IPAddress.Loopback);
        services.AddHealthChecks().AddZabbixActiveProxy("proxy-01", configure: o => o.DegradedFillFraction = 0.5);
        using ServiceProvider provider = services.BuildValidated();

        HealthReportEntry entry = (await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-active-proxy-proxy-01"];

        Assert.Equal(HealthStatus.Healthy, entry.Status);                                      // nothing stored, nothing refused
        Assert.Equal(["proxy", "zabbix"], entry.Tags.Order(StringComparer.Ordinal));
        Assert.Equal(0, entry.Data["stored"]);
    }

    [Fact]
    public async Task A_passive_proxy_s_check_reads_its_listening_state()
    {
        var services = new ServiceCollection();
        services.AddZabbixPassiveProxy("proxy-dmz").WithVersion("7.4").Listen(IPAddress.Loopback, 0).AllowServer(IPAddress.Loopback).AllowPeer(IPAddress.Loopback);
        services.AddHealthChecks().AddZabbixPassiveProxy("proxy-dmz");
        using ServiceProvider provider = services.BuildValidated();
        HealthCheckService checks = provider.GetRequiredService<HealthCheckService>();
        ZabbixPassiveProxy proxy = provider.GetRequiredKeyedService<ZabbixPassiveProxy>("proxy-dmz");

        HealthReportEntry before = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-passive-proxy-proxy-dmz"];
        await proxy.StartAsync(TestContext.Current.CancellationToken);
        HealthReportEntry listening = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-passive-proxy-proxy-dmz"];
        await proxy.StopAsync(TestContext.Current.CancellationToken);
        HealthReportEntry stopped = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-passive-proxy-proxy-dmz"];

        Assert.Equal((HealthStatus.Degraded, HealthStatus.Healthy, HealthStatus.Unhealthy), (before.Status, listening.Status, stopped.Status));
        Assert.Equal(["proxy", "zabbix"], listening.Tags.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_passive_proxy_that_listens_reports_its_status_when_that_is_worse()
    {
        var services = new ServiceCollection();
        services.AddZabbixPassiveProxy("proxy-dmz").WithVersion("7.4").Listen(IPAddress.Loopback, 0).AllowServer(IPAddress.Loopback).AllowPeer(IPAddress.Loopback);
        services.AddHealthChecks().AddZabbixPassiveProxy("proxy-dmz", failureStatus: HealthStatus.Degraded);
        using ServiceProvider provider = services.BuildValidated();
        ZabbixPassiveProxy proxy = provider.GetRequiredKeyedService<ZabbixPassiveProxy>("proxy-dmz");
        await proxy.StartAsync(TestContext.Current.CancellationToken);
        proxy.Status.Faulted("send", new InvalidOperationException("the store broke"));

        HealthReportEntry entry = (await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-passive-proxy-proxy-dmz"];
        await proxy.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, entry.Status);
        Assert.IsType<InvalidOperationException>(entry.Exception);
    }

    [Fact]
    public async Task An_active_proxy_whose_trapper_stopped_listening_reports_the_failure_status()
    {
        await using var server = new FakeProxyServer();
        await server.StartAsync();
        var services = new ServiceCollection();
        // Configured when the start returns, so the trapper alone decides the check.
        services.AddZabbixActiveProxy("proxy-01").WithServer(server.Node.ToDnsEndPoint()).Listen(IPAddress.Loopback, 0).AllowPeer(IPAddress.Loopback)
            .Configure(o => o.WaitForServerAtStart = true);
        services.AddHealthChecks().AddZabbixActiveProxy("proxy-01", failureStatus: HealthStatus.Degraded);
        using ServiceProvider provider = services.BuildValidated();
        ZabbixActiveProxy proxy = provider.GetRequiredKeyedService<ZabbixActiveProxy>("proxy-01");
        HealthCheckService checks = provider.GetRequiredService<HealthCheckService>();
        await proxy.StartAsync(TestContext.Current.CancellationToken);
        ZabbixListener trapper = Assert.IsType<ZabbixListener>(proxy.Listener);

        HealthReportEntry listening = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-active-proxy-proxy-01"];
        await trapper.StopAsync(TestContext.Current.CancellationToken);
        HealthReportEntry stopped = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-active-proxy-proxy-01"];
        await proxy.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Healthy, listening.Status);
        Assert.Equal(HealthStatus.Degraded, stopped.Status);
        Assert.Contains("isn't listening", stopped.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_listener_s_check_is_healthy_while_it_accepts_and_reports_the_failure_status_otherwise()
    {
        var services = new ServiceCollection();
        services.AddZabbixListener("intake").Listen(new IPEndPoint(IPAddress.Loopback, 0)).AllowPeer(IPAddress.Loopback)
            .OnRequest((ZabbixRequest _, CancellationToken _) => ValueTask.FromResult(ReadOnlyMemory<byte>.Empty));
        services.AddHealthChecks().AddZabbixListener("intake", failureStatus: HealthStatus.Degraded, timeout: TimeSpan.FromSeconds(5));
        await using ServiceProvider provider = services.BuildValidated();
        HealthCheckService checks = provider.GetRequiredService<HealthCheckService>();
        ZabbixListener listener = provider.GetRequiredKeyedService<ZabbixListener>("intake");

        HealthReportEntry before = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-listener-intake"];
        await listener.StartAsync(TestContext.Current.CancellationToken);
        HealthReportEntry accepting = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-listener-intake"];
        await listener.StopAsync(TestContext.Current.CancellationToken);
        HealthReportEntry stopped = (await checks.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-listener-intake"];

        Assert.Equal((HealthStatus.Degraded, HealthStatus.Healthy, HealthStatus.Degraded), (before.Status, accepting.Status, stopped.Status));
        Assert.Equal(["listener", "zabbix"], accepting.Tags.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_check_takes_the_caller_s_name_failure_status_and_tags_for_every_component()
    {
        var services = new ServiceCollection();
        services.AddHealthChecks()
            .AddZabbixPushAgent("push", name: "a", failureStatus: HealthStatus.Degraded, tags: ["ready"])
            .AddZabbixActiveAgent("active", name: "b", failureStatus: HealthStatus.Degraded, tags: ["ready"])
            .AddZabbixPassiveAgent("passive", name: "c", failureStatus: HealthStatus.Degraded, tags: ["ready"])
            .AddZabbixActiveProxy("proxy", name: "d", failureStatus: HealthStatus.Degraded, tags: ["ready"])
            .AddZabbixPassiveProxy("dmz", name: "e", failureStatus: HealthStatus.Degraded, tags: ["ready"])
            .AddZabbixListener("intake", name: "f", failureStatus: HealthStatus.Degraded, tags: ["ready"]);
        using ServiceProvider provider = services.BuildServiceProvider();

        IReadOnlyList<HealthCheckRegistration> registrations = [.. provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>().Value.Registrations];

        Assert.Equal(["a", "b", "c", "d", "e", "f"], registrations.Select(registration => registration.Name));
        Assert.All(registrations, registration => Assert.Equal(HealthStatus.Degraded, registration.FailureStatus));
        Assert.All(registrations, registration => Assert.Equal(["ready"], registration.Tags));
    }

    [Fact]
    public void Every_check_passes_its_timeout_to_its_registration()
    {
        var services = new ServiceCollection();
        services.AddHealthChecks()
            .AddZabbixPushAgent("push", timeout: TimeSpan.FromSeconds(1))
            .AddZabbixActiveAgent("active", timeout: TimeSpan.FromSeconds(2))
            .AddZabbixPassiveAgent("passive", timeout: TimeSpan.FromSeconds(3))
            .AddZabbixActiveProxy("proxy", timeout: TimeSpan.FromSeconds(4))
            .AddZabbixPassiveProxy("dmz", timeout: TimeSpan.FromSeconds(5))
            .AddZabbixListener("intake", timeout: TimeSpan.FromSeconds(6))
            .AddZabbixClient("prod", timeout: TimeSpan.FromSeconds(7));
        using ServiceProvider provider = services.BuildServiceProvider();

        IReadOnlyList<HealthCheckRegistration> registrations = [.. provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>().Value.Registrations];

        Assert.Equal([1, 2, 3, 4, 5, 6, 7], registrations.Select(registration => registration.Timeout.TotalSeconds));
    }

    [Fact]
    public async Task A_passive_proxy_s_check_takes_thresholds_and_reports_degraded_at_the_fill_they_name()
    {
        var services = new ServiceCollection();
        services.AddZabbixPassiveProxy("proxy-dmz").WithVersion("7.4").Listen(IPAddress.Loopback, 0).AllowServer(IPAddress.Loopback).AllowPeer(IPAddress.Loopback);
        services.AddHealthChecks()
            .AddZabbixPassiveProxy("proxy-dmz", name: "defaults")
            .AddZabbixPassiveProxy("proxy-dmz", name: "half", configure: o => o.DegradedFillFraction = 0.5);
        using ServiceProvider provider = services.BuildValidated();
        ZabbixPassiveProxy proxy = provider.GetRequiredKeyedService<ZabbixPassiveProxy>("proxy-dmz");
        await proxy.StartAsync(TestContext.Current.CancellationToken);
        await using var store = new ZabbixMemoryStore<ZabbixValue>(new ZabbixStorePolicy<ZabbixValue> { MaxItems = 10 });
        proxy.Status.Attach(store);
        for (int i = 0; i < 6; i++) store.TryWrite(new ZabbixValue("h", "k", "1", DateTimeOffset.UtcNow));

        HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);
        await proxy.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Healthy, report.Entries["defaults"].Status);
        Assert.Equal(HealthStatus.Degraded, report.Entries["half"].Status);
    }

    [Fact]
    public async Task A_failing_agent_check_reports_the_failure_status_its_registration_names()
    {
        var status = new ZabbixComponentStatus("edge");
        status.Faulted("send", new InvalidOperationException("the loop broke"));
        var check = new ZabbixComponentHealthCheck(status, new FakeTimeProvider());
        var context = new HealthCheckContext { Registration = new HealthCheckRegistration("edge", check, HealthStatus.Degraded, tags: null) };

        HealthCheckResult reported = await check.CheckHealthAsync(context, TestContext.Current.CancellationToken);
        HealthCheckResult unregistered = await check.CheckHealthAsync(Context, TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, reported.Status);
        Assert.IsType<InvalidOperationException>(reported.Exception);
        Assert.Equal(HealthStatus.Unhealthy, unregistered.Status);                              // no registration: the default
    }

    [Fact]
    public async Task A_stopped_passive_proxy_reports_the_failure_status_its_registration_names()
    {
        var services = new ServiceCollection();
        services.AddZabbixPassiveProxy("proxy-dmz").WithVersion("7.4").Listen(IPAddress.Loopback, 0).AllowServer(IPAddress.Loopback).AllowPeer(IPAddress.Loopback);
        services.AddHealthChecks().AddZabbixPassiveProxy("proxy-dmz", failureStatus: HealthStatus.Degraded);
        using ServiceProvider provider = services.BuildValidated();
        ZabbixPassiveProxy proxy = provider.GetRequiredKeyedService<ZabbixPassiveProxy>("proxy-dmz");
        await proxy.StartAsync(TestContext.Current.CancellationToken);
        await proxy.StopAsync(TestContext.Current.CancellationToken);

        HealthReportEntry stopped = (await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["zabbix-passive-proxy-proxy-dmz"];

        Assert.Equal(HealthStatus.Degraded, stopped.Status);
    }

    [Fact]
    public void A_check_s_arguments_and_thresholds_are_checked_where_they_are_set()
    {
        IHealthChecksBuilder checks = new ServiceCollection().AddHealthChecks();

        Assert.Throws<ArgumentNullException>(() => checks.AddZabbixPushAgent(null!));
        Assert.Throws<ArgumentException>(() => checks.AddZabbixActiveProxy(string.Empty));
        Assert.Throws<ArgumentNullException>(() => ((IHealthChecksBuilder)null!).AddZabbixPassiveAgent("edge"));
        Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => checks.AddZabbixPushAgent("edge", configure: o => o.StaleAfter = TimeSpan.Zero));
        Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => checks.AddZabbixActiveAgent("edge", configure: o => o.DegradedFillFraction = 2));
    }

    [Fact]
    public void Every_named_host_is_resolved_by_its_name()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("edge").AddServerActive("zbx1").AddServerActive("zbx2");
        services.AddZabbixActiveAgent("roamer").AddServerActive("zbx1");
        services.AddZabbixActiveProxy("proxy").WithServer("zbx1").Listen(System.Net.IPAddress.Any, 0).AllowPeer(System.Net.IPAddress.Loopback);
        using ServiceProvider provider = services.BuildValidated();

        Assert.Equal("edge", Assert.Single(provider.GetRequiredKeyedService<IReadOnlyList<ZabbixComponentStatus>>("edge")).Name);   // one per destination once started
        Assert.Equal("roamer", Assert.Single(provider.GetRequiredKeyedService<IReadOnlyList<ZabbixComponentStatus>>("roamer")).Name);
        Assert.NotNull(provider.GetRequiredKeyedService<ZabbixActiveProxy>("proxy"));
    }
}
