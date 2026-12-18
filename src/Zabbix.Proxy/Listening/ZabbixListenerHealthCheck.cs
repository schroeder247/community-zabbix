// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Community.Zabbix.Listening;

/// <summary>
/// The health of a component that answers only while it listens, a passive agent, a passive proxy or a listener: healthy
/// while its listener accepts, degraded before it starts (a registered listener, which exists before it starts, isn't
/// accepting yet, and reports the failure status), and unhealthy, or the failure status its registration names, when
/// it stopped listening.
/// </summary>
/// <param name="name">The component's name.</param>
/// <param name="role">What it is, for the message: <c>agent</c>, <c>proxy</c> or <c>listener</c>.</param>
/// <param name="listener">Reads its listener when the check runs; <see langword="null"/> before it starts.</param>
internal sealed class ZabbixListenerHealthCheck(string name, string role, Func<ZabbixListener?> listener) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(listener() switch
        {
            null => HealthCheckResult.Degraded($"{name}: the {role} has not started"),
            { IsAccepting: true } listening => HealthCheckResult.Healthy($"{name}: listening on {string.Join(", ", listening.LocalEndPoints)}, {listening.InFlight} connection(s) in flight"),
            _ => new HealthCheckResult(context?.Registration?.FailureStatus ?? HealthStatus.Unhealthy, $"{name}: the {role} isn't listening"),
        });
}
