// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Puts an agent or a proxy on a container's health checks, under the caller's name and tags or the defaults: the
/// <c>zabbix</c> tag and its role's, <c>agent</c> or <c>proxy</c>. The one registration every <c>IHealthChecksBuilder</c>
/// extension of the agents and proxies makes; the check resolves its component by name when it runs.
/// </summary>
internal static class ZabbixComponentHealthChecks
{
    /// <summary>The tag of an agent's check.</summary>
    public const string Agent = "agent";

    /// <summary>The tag of a proxy's check.</summary>
    public const string Proxy = "proxy";

    /// <summary>
    /// A check over a push or active agent's statuses, or an active proxy's: as healthy as its worst destination. The
    /// statuses are read when the check runs, so destinations built at start are seen.
    /// </summary>
    /// <param name="builder">The container's health checks.</param>
    /// <param name="name">The check's name.</param>
    /// <param name="statuses">Reads the component's statuses from the container.</param>
    /// <param name="configure">Sets the thresholds; the defaults when <see langword="null"/>.</param>
    /// <param name="failureStatus">What a failing check reports; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags; <c>zabbix</c> and <paramref name="role"/> when <see langword="null"/>.</param>
    /// <param name="timeout">How long the check may take; the health check service's default when <see langword="null"/>.</param>
    /// <param name="role">The role's tag: <see cref="Agent"/> or <see cref="Proxy"/>.</param>
    /// <param name="alongside">
    /// Reads, from the container, a check of something else the component needs, a proxy's listener, whose state counts as
    /// a destination's does; the reader gives <see langword="null"/> when there's nothing to check. None when <see langword="null"/>.
    /// </param>
    /// <returns>The health checks.</returns>
    /// <exception cref="OptionsValidationException">The thresholds don't validate.</exception>
    public static IHealthChecksBuilder AddStatuses(IHealthChecksBuilder builder, string name, Func<IServiceProvider, IReadOnlyList<ZabbixComponentStatus>> statuses,
        Action<ZabbixComponentHealthCheckOptions>? configure, HealthStatus? failureStatus, IEnumerable<string>? tags, TimeSpan? timeout, string role,
        Func<IServiceProvider, Func<IHealthCheck?>>? alongside = null)
    {
        var options = new ZabbixComponentHealthCheckOptions();
        configure?.Invoke(options);
        List<string> failures = [.. new IValidateOptions<ZabbixComponentHealthCheckOptions>[] { new ZabbixComponentHealthCheckOptionsValidator(), new ZabbixComponentHealthCheckStaleAfterValidator() }
            .Select(validator => validator.Validate(name, options)).Where(result => result.Failed).SelectMany(result => result.Failures ?? [])];
        if (failures.Count > 0) throw new OptionsValidationException(name, typeof(ZabbixComponentHealthCheckOptions), failures);
        return Add(builder, name, provider => new Destinations(() => statuses(provider), alongside?.Invoke(provider), provider.GetService<TimeProvider>(), options, role), failureStatus, tags, timeout, role);
    }

    /// <summary>A check of the caller's own, under the caller's name and tags or the defaults.</summary>
    /// <param name="builder">The container's health checks.</param>
    /// <param name="name">The check's name.</param>
    /// <param name="check">Makes the check from the container.</param>
    /// <param name="failureStatus">What a failing check reports; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags; <c>zabbix</c> and <paramref name="role"/> when <see langword="null"/>.</param>
    /// <param name="timeout">How long the check may take; the health check service's default when <see langword="null"/>.</param>
    /// <param name="role">The role's tag: <see cref="Agent"/> or <see cref="Proxy"/>.</param>
    /// <returns>The health checks.</returns>
    public static IHealthChecksBuilder Add(IHealthChecksBuilder builder, string name, Func<IServiceProvider, IHealthCheck> check, HealthStatus? failureStatus, IEnumerable<string>? tags,
        TimeSpan? timeout, string role)
        => builder.Add(new HealthCheckRegistration(name, check, failureStatus, tags ?? ["zabbix", role], timeout));

    /// <summary>The check's name: the caller's, or the default made of the component's kind and name.</summary>
    /// <param name="name">The caller's name for the check, if any.</param>
    /// <param name="kind">The component's kind, as the default spells it: <c>active-agent</c>.</param>
    /// <param name="component">The component's name, the key it's registered under.</param>
    /// <returns>The check's name.</returns>
    public static string NameOf(string? name, string kind, string component) => name ?? $"zabbix-{kind}-{component}";

    // The worst of the destinations and of what the component needs alongside them; the first of equals, so a healthy
    // report carries a destination's data.
    private sealed class Destinations(Func<IReadOnlyList<ZabbixComponentStatus>> statuses, Func<IHealthCheck?>? alongside, TimeProvider? time,
        ZabbixComponentHealthCheckOptions options, string role) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            HealthCheckResult? worst = null;
            foreach (ZabbixComponentStatus status in statuses())
            {
                HealthCheckResult result = await new ZabbixComponentHealthCheck(status, time) { DegradedFillFraction = options.DegradedFillFraction, StaleAfter = options.StaleAfter }
                    .CheckHealthAsync(context, cancellationToken).ConfigureAwait(false);
                if (worst is not { } held || result.Status < held.Status) worst = result;
            }
            if (alongside?.Invoke() is { } check)
            {
                HealthCheckResult result = await check.CheckHealthAsync(context, cancellationToken).ConfigureAwait(false);
                if (worst is not { } held || result.Status < held.Status) worst = result;
            }
            return worst ?? HealthCheckResult.Degraded($"the {role} has not started");
        }
    }
}
