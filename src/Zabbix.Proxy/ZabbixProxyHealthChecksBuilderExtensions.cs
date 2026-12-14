// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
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
/// name it's given, when the check runs. A web host maps the checks with <c>MapHealthChecks</c>, and an agent's
/// <c>AddHealthReports()</c> (<see cref="ZabbixHealthReportsAgentBuilderExtensions"/>) sends or answers them as items.
/// <c>Community.Zabbix.Agent</c> adds the push and active agents' checks.
/// </summary>
/// <remarks>
/// A component that only answers while it listens, a passive agent or a listener, is healthy while its listener accepts,
/// and unhealthy, or the failure status its registration names, when it doesn't. A proxy is checked as an agent is
/// (<see cref="ZabbixComponentHealthCheck"/>): unhealthy when values wait and nothing has reached the server for a while,
/// degraded when its store fills or the server refuses a page. A proxy's check also reads its listener, a passive proxy's
/// or an active proxy's trapper once it runs, and reports the worse of the two.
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
    /// <param name="timeout">How long the check may take; the health check service's default when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentException"><paramref name="agentName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="agentName"/> is <see langword="null"/>.</exception>
    public static IHealthChecksBuilder AddZabbixPassiveAgent(this IHealthChecksBuilder builder, string agentName, string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(agentName);
        return ZabbixComponentHealthChecks.Add(builder, ZabbixComponentHealthChecks.NameOf(name, "passive-agent", agentName), provider =>
        {
            ZabbixPassiveAgent agent = provider.GetRequiredKeyedService<ZabbixPassiveAgent>(agentName);
            return new ZabbixListenerHealthCheck(agent.Name, ZabbixComponentHealthChecks.Agent, () => agent.Listener);
        }, failureStatus, tags, timeout, ZabbixComponentHealthChecks.Agent);
    }

    /// <summary>
    /// Adds a check of the active proxy registered as <paramref name="proxyName"/>: unhealthy when values wait and nothing has
    /// reached the server for a while, or when its trapper stopped listening, and degraded when its store fills or the server
    /// refuses a page. The worse of its uploads and its trapper decides.
    /// </summary>
    /// <param name="builder">The application's health checks.</param>
    /// <param name="proxyName">The proxy's name, as <c>AddZabbixActiveProxy</c> registered it.</param>
    /// <param name="name">The check's name; <c>zabbix-active-proxy-{proxyName}</c> when <see langword="null"/>.</param>
    /// <param name="failureStatus">What the check reports when the proxy is unhealthy; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags, to filter checks by; <c>zabbix</c> and <c>proxy</c> when <see langword="null"/>.</param>
    /// <param name="timeout">How long the check may take; the health check service's default when <see langword="null"/>.</param>
    /// <param name="configure">Sets the thresholds; the defaults when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentException"><paramref name="proxyName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="proxyName"/> is <see langword="null"/>.</exception>
    /// <exception cref="OptionsValidationException">The thresholds don't validate.</exception>
    public static IHealthChecksBuilder AddZabbixActiveProxy(this IHealthChecksBuilder builder, string proxyName, string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null, TimeSpan? timeout = null, Action<ZabbixComponentHealthCheckOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(proxyName);
        return ZabbixComponentHealthChecks.AddStatuses(builder, ZabbixComponentHealthChecks.NameOf(name, "active-proxy", proxyName),
            provider => [provider.GetRequiredKeyedService<ZabbixActiveProxy>(proxyName).Status], configure, failureStatus, tags, timeout, ZabbixComponentHealthChecks.Proxy,
            provider =>
            {
                // The trapper exists only while the proxy runs, and only when a Listen verb or UseTrapper opened one: otherwise the uploads decide.
                ZabbixActiveProxy proxy = provider.GetRequiredKeyedService<ZabbixActiveProxy>(proxyName);
                return () => proxy.Listener is { } trapper ? new ZabbixListenerHealthCheck(proxy.Name, ZabbixComponentHealthChecks.Proxy, () => trapper) : null;
            });
    }

    /// <summary>
    /// Adds a check of the passive proxy registered as <paramref name="proxyName"/>: degraded before it starts, unhealthy when
    /// it stopped listening, and otherwise what its status says, as an active proxy's does. The worse of the two decides.
    /// </summary>
    /// <param name="builder">The application's health checks.</param>
    /// <param name="proxyName">The proxy's name, as <c>AddZabbixPassiveProxy</c> registered it.</param>
    /// <param name="name">The check's name; <c>zabbix-passive-proxy-{proxyName}</c> when <see langword="null"/>.</param>
    /// <param name="failureStatus">What the check reports when the proxy isn't listening; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags, to filter checks by; <c>zabbix</c> and <c>proxy</c> when <see langword="null"/>.</param>
    /// <param name="timeout">How long the check may take; the health check service's default when <see langword="null"/>.</param>
    /// <param name="configure">Sets the thresholds of its status, as an active proxy's; the defaults when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentException"><paramref name="proxyName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="proxyName"/> is <see langword="null"/>.</exception>
    /// <exception cref="OptionsValidationException">The thresholds don't validate.</exception>
    public static IHealthChecksBuilder AddZabbixPassiveProxy(this IHealthChecksBuilder builder, string proxyName, string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null, TimeSpan? timeout = null, Action<ZabbixComponentHealthCheckOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(proxyName);
        return ZabbixComponentHealthChecks.AddStatuses(builder, ZabbixComponentHealthChecks.NameOf(name, "passive-proxy", proxyName),
            provider => [provider.GetRequiredKeyedService<ZabbixPassiveProxy>(proxyName).Status], configure, failureStatus, tags, timeout, ZabbixComponentHealthChecks.Proxy,
            provider =>
            {
                ZabbixPassiveProxy proxy = provider.GetRequiredKeyedService<ZabbixPassiveProxy>(proxyName);
                var listening = new ZabbixListenerHealthCheck(proxy.Name, ZabbixComponentHealthChecks.Proxy, () => proxy.Listener);
                return () => listening;
            });
    }

    /// <summary>
    /// Adds a check of the listener registered as <paramref name="listenerName"/>: healthy while it accepts connections, and
    /// the failure status otherwise, before it starts and after it stopped.
    /// </summary>
    /// <param name="builder">The application's health checks.</param>
    /// <param name="listenerName">The listener's name, as <c>AddZabbixListener</c> registered it.</param>
    /// <param name="name">The check's name; <c>zabbix-listener</c>, or <c>zabbix-listener-{listenerName}</c> for a named listener, when <see langword="null"/>.</param>
    /// <param name="failureStatus">What the check reports when the listener isn't accepting; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags, to filter checks by; <c>zabbix</c> and <c>listener</c> when <see langword="null"/>.</param>
    /// <param name="timeout">How long the check may take; the health check service's default when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="listenerName"/> is <see langword="null"/>.</exception>
    public static IHealthChecksBuilder AddZabbixListener(this IHealthChecksBuilder builder, string listenerName, string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(listenerName);
        string check = name ?? (listenerName.Length == 0 ? "zabbix-listener" : "zabbix-listener-" + listenerName);
        return builder.Add(new HealthCheckRegistration(check, provider =>
        {
            // A registered listener exists from the start and isn't accepting until the host starts it: that is a failure,
            // as a stopped one is, so a readiness probe waits for it.
            ZabbixListener listener = provider.GetRequiredKeyedService<ZabbixListener>(listenerName);
            return new ZabbixListenerHealthCheck(listenerName, Listener, () => listener);
        }, failureStatus, tags ?? ["zabbix", Listener], timeout));
    }

    // The tag of a listener's check, and its role in the check's words.
    private const string Listener = "listener";
}
