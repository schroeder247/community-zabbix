// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Hosting;
using Community.Zabbix.Listening;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Adds the health of this package's components to an application's health checks, as a library adds a check for what it
/// connects to: <c>services.AddHealthChecks().AddZabbixActiveProxy("proxy-01")</c>. Each check resolves the component its
/// registration (<c>AddZabbixPassiveAgent</c>, <c>AddZabbixActiveProxy</c>, <c>AddZabbixPassiveProxy</c>) made under the
/// name it's given, when the check runs. A web host maps the checks with <c>MapHealthChecks</c>, and a worker publishes
/// them through an <c>IHealthCheckPublisher</c>. <c>Community.Zabbix.Agent</c> adds the push and active agents' checks.
/// </summary>
/// <remarks>
/// A component that only answers while it listens, a passive agent or a passive proxy, is healthy while its listener
/// accepts, degraded before it starts, and unhealthy when it stopped listening. An active proxy, which uploads to its
/// server, is checked as an agent is (<see cref="ZabbixComponentHealthCheck"/>): unhealthy when values wait and nothing
/// has reached the server for a while, degraded when its store fills or the server refuses a page.
/// </remarks>
public static class ZabbixProxyHealthChecksBuilderExtensions
{
    /// <summary>
    /// Adds a check of the passive agent registered as <paramref name="agentName"/>: healthy while it listens, degraded before
    /// it starts, and unhealthy when it stopped listening.
    /// </summary>
    /// <param name="builder">The application's health checks.</param>
    /// <param name="agentName">The agent's name, as <c>AddZabbixPassiveAgent</c> registered it.</param>
    /// <param name="name">The check's name; <c>zabbix-passive-agent-{agentName}</c> when <see langword="null"/>.</param>
    /// <param name="failureStatus">What the check reports when the agent isn't listening; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags, to filter checks by; <c>zabbix</c> and <c>agent</c> when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentException"><paramref name="agentName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="agentName"/> is <see langword="null"/>.</exception>
    public static IHealthChecksBuilder AddZabbixPassiveAgent(this IHealthChecksBuilder builder, string agentName, string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(agentName);
        return ZabbixComponentHealthChecks.Add(builder, ZabbixComponentHealthChecks.NameOf(name, "passive-agent", agentName), provider =>
        {
            ZabbixPassiveAgent agent = provider.GetRequiredKeyedService<ZabbixPassiveAgent>(agentName);
            return new ZabbixListenerHealthCheck(agent.Name, ZabbixComponentHealthChecks.Agent, () => agent.Listener);
        }, failureStatus, tags, ZabbixComponentHealthChecks.Agent);
    }

    /// <summary>
    /// Adds a check of the active proxy registered as <paramref name="proxyName"/>: unhealthy when values wait and nothing has
    /// reached the server for a while, and degraded when its store fills or the server refuses a page.
    /// </summary>
    /// <param name="builder">The application's health checks.</param>
    /// <param name="proxyName">The proxy's name, as <c>AddZabbixActiveProxy</c> registered it.</param>
    /// <param name="name">The check's name; <c>zabbix-active-proxy-{proxyName}</c> when <see langword="null"/>.</param>
    /// <param name="failureStatus">What the check reports when the proxy is unhealthy; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags, to filter checks by; <c>zabbix</c> and <c>proxy</c> when <see langword="null"/>.</param>
    /// <param name="configure">Sets the thresholds; the defaults when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentException"><paramref name="proxyName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="proxyName"/> is <see langword="null"/>.</exception>
    /// <exception cref="OptionsValidationException">The thresholds don't validate.</exception>
    public static IHealthChecksBuilder AddZabbixActiveProxy(this IHealthChecksBuilder builder, string proxyName, string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null, Action<ZabbixComponentHealthCheckOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(proxyName);
        return ZabbixComponentHealthChecks.AddStatuses(builder, ZabbixComponentHealthChecks.NameOf(name, "active-proxy", proxyName),
            provider => [provider.GetRequiredKeyedService<ZabbixActiveProxy>(proxyName).Status], configure, failureStatus, tags, ZabbixComponentHealthChecks.Proxy);
    }

    /// <summary>
    /// Adds a check of the passive proxy registered as <paramref name="proxyName"/>: healthy while it listens, degraded before
    /// it starts, and unhealthy when it stopped listening.
    /// </summary>
    /// <param name="builder">The application's health checks.</param>
    /// <param name="proxyName">The proxy's name, as <c>AddZabbixPassiveProxy</c> registered it.</param>
    /// <param name="name">The check's name; <c>zabbix-passive-proxy-{proxyName}</c> when <see langword="null"/>.</param>
    /// <param name="failureStatus">What the check reports when the proxy isn't listening; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags, to filter checks by; <c>zabbix</c> and <c>proxy</c> when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentException"><paramref name="proxyName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="proxyName"/> is <see langword="null"/>.</exception>
    public static IHealthChecksBuilder AddZabbixPassiveProxy(this IHealthChecksBuilder builder, string proxyName, string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(proxyName);
        return ZabbixComponentHealthChecks.Add(builder, ZabbixComponentHealthChecks.NameOf(name, "passive-proxy", proxyName), provider =>
        {
            ZabbixPassiveProxy proxy = provider.GetRequiredKeyedService<ZabbixPassiveProxy>(proxyName);
            return new ZabbixListenerHealthCheck(proxy.Name, ZabbixComponentHealthChecks.Proxy, () => proxy.Listener);
        }, failureStatus, tags, ZabbixComponentHealthChecks.Proxy);
    }
}
