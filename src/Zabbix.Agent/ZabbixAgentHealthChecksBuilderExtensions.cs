// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Adds the health of this package's agents to an application's health checks, as a library adds a check for what it
/// connects to: <c>services.AddHealthChecks().AddZabbixActiveAgent("web-01")</c>. Each check resolves the agent its
/// registration (<c>AddZabbixPushAgent</c>, <c>AddZabbixActiveAgent</c>) made under the name it's given, when the check runs.
/// A web host maps the checks with <c>MapHealthChecks</c>, and an agent's <c>AddHealthReports()</c>
/// (<see cref="ZabbixHealthReportsAgentBuilderExtensions"/>, <see cref="ZabbixHealthReportsPushAgentBuilderExtensions"/>) sends or answers them as items.
/// <c>Community.Zabbix.Proxy</c> adds the passive agent's and the proxies' checks.
/// </summary>
/// <remarks>
/// A check reports what <see cref="ZabbixComponentHealthCheck"/> says for each of the agent's destinations, and the worst
/// of them: unhealthy when values wait and nothing has reached the server for a while, degraded when a store fills or the
/// server refuses a batch. An agent built by its own builder, outside the application's container, takes a
/// <see cref="ZabbixComponentHealthCheck"/> over its <c>Status</c> instead.
/// </remarks>
public static class ZabbixAgentHealthChecksBuilderExtensions
{
    /// <summary>
    /// Adds a check of the push agent registered as <paramref name="agentName"/>: as healthy as its worst destination.
    /// </summary>
    /// <param name="builder">The application's health checks.</param>
    /// <param name="agentName">The agent's name, as <c>AddZabbixPushAgent</c> registered it.</param>
    /// <param name="name">The check's name; <c>zabbix-push-agent-{agentName}</c> when <see langword="null"/>.</param>
    /// <param name="failureStatus">What the check reports when the agent is unhealthy; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags, to filter checks by; <c>zabbix</c> and <c>agent</c> when <see langword="null"/>.</param>
    /// <param name="timeout">How long the check may take; the health check service's default when <see langword="null"/>.</param>
    /// <param name="configure">Sets the thresholds; the defaults when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentException"><paramref name="agentName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="agentName"/> is <see langword="null"/>.</exception>
    /// <exception cref="OptionsValidationException">The thresholds don't validate.</exception>
    public static IHealthChecksBuilder AddZabbixPushAgent(this IHealthChecksBuilder builder, string agentName, string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null, TimeSpan? timeout = null, Action<ZabbixComponentHealthCheckOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(agentName);
        return ZabbixComponentHealthChecks.AddStatuses(builder, ZabbixComponentHealthChecks.NameOf(name, "push-agent", agentName),
            provider => provider.GetRequiredKeyedService<ZabbixPushAgent>(agentName).Statuses, configure, failureStatus, tags, timeout, ZabbixComponentHealthChecks.Agent);
    }

    /// <summary>
    /// Adds a check of the active agent registered as <paramref name="agentName"/>: as healthy as its worst destination.
    /// </summary>
    /// <param name="builder">The application's health checks.</param>
    /// <param name="agentName">The agent's name, as <c>AddZabbixActiveAgent</c> registered it.</param>
    /// <param name="name">The check's name; <c>zabbix-active-agent-{agentName}</c> when <see langword="null"/>.</param>
    /// <param name="failureStatus">What the check reports when the agent is unhealthy; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags, to filter checks by; <c>zabbix</c> and <c>agent</c> when <see langword="null"/>.</param>
    /// <param name="timeout">How long the check may take; the health check service's default when <see langword="null"/>.</param>
    /// <param name="configure">Sets the thresholds; the defaults when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentException"><paramref name="agentName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="agentName"/> is <see langword="null"/>.</exception>
    /// <exception cref="OptionsValidationException">The thresholds don't validate.</exception>
    public static IHealthChecksBuilder AddZabbixActiveAgent(this IHealthChecksBuilder builder, string agentName, string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null, TimeSpan? timeout = null, Action<ZabbixComponentHealthCheckOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(agentName);
        return ZabbixComponentHealthChecks.AddStatuses(builder, ZabbixComponentHealthChecks.NameOf(name, "active-agent", agentName),
            provider => provider.GetRequiredKeyedService<ZabbixActiveAgent>(agentName).Statuses, configure, failureStatus, tags, timeout, ZabbixComponentHealthChecks.Agent);
    }
}
