// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using Community.Zabbix.Diagnostics;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Reports an agent's or a proxy's health to the host's health checks: the component's own dependency, the server it
/// delivers to, never the things it monitors. In order:
/// <list type="bullet">
/// <item><b>Unhealthy</b>, or the failure status its registration names, when one of its loops is faulting (<see cref="ZabbixComponentStatus.Fault"/>), or when values are
/// waiting (in the store or held by the send loop) and nothing has been delivered for longer than
/// <see cref="StaleAfter"/> (counted from the start when nothing ever was): the destination is down and the loss window
/// is approaching;</item>
/// <item><b>Degraded</b> when an active agent has had no item list, or an active proxy no configuration, since the start
/// (<see cref="ZabbixComponentStatus.LastConfigured"/>): the start no longer waits for it, so readiness shows the wait;
/// when the store is past <see cref="DegradedFillFraction"/> of its cap, when the send loop holds a
/// batch the destination did not take (a failure or a paused upload), when the latest final answer was a rejection, or
/// when nothing has been delivered in the <see cref="StaleAfter"/> since the start: an agent is not healthy on faith;</item>
/// <item><b>Healthy</b> otherwise.</item>
/// </list>
/// </summary>
public sealed class ZabbixComponentHealthCheck : IHealthCheck
{
    private readonly ZabbixComponentStatus _status;
    private readonly TimeProvider _time;

    /// <summary>A check over <paramref name="status"/>, on the system's clock.</summary>
    /// <param name="status">The agent's or the proxy's status.</param>
    /// <exception cref="ArgumentNullException"><paramref name="status"/> is <see langword="null"/>.</exception>
    public ZabbixComponentHealthCheck(ZabbixComponentStatus status)
        : this(status, time: null)
    {
    }

    /// <summary>A check over <paramref name="status"/>, on <paramref name="time"/>.</summary>
    /// <param name="status">The agent's or the proxy's status.</param>
    /// <param name="time">The clock; the system's when <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="status"/> is <see langword="null"/>.</exception>
    public ZabbixComponentHealthCheck(ZabbixComponentStatus status, TimeProvider? time)
    {
        ArgumentNullException.ThrowIfNull(status);
        _status = status;
        _time = time ?? TimeProvider.System;
        _ = status.Silence(_time);                                                // the status's proof is on this clock from now on
    }

    /// <summary>The store's fill, as a fraction of its cap, past which the component is degraded.</summary>
    public double DegradedFillFraction { get; init; } = 0.8;

    /// <summary>
    /// How long values may wait undelivered before the component is unhealthy, and the grace after start before a component
    /// that has delivered nothing is degraded. Measured on the clock's monotonic time (<see cref="TimeProvider.GetElapsedTime(long)"/>),
    /// so a step of the wall clock neither hides a dead destination nor flags a live one.
    /// </summary>
    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromMinutes(5);

    /// <inheritdoc/>
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        int stored = _status.Stored;
        int held = _status.Held;
        var data = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["stored"] = stored,
            ["held"] = held,
            ["delivered"] = _status.DeliveredCount,
            ["failed"] = _status.FailedCount,
            ["rejected"] = _status.RejectedCount,
            ["abandoned"] = _status.AbandonedCount,
        };
        if (_status.MaxItems is { } maxItems) data["maxItems"] = maxItems;
        if (_status.StartedAt is { } started) data["startedAt"] = started;
        if (_status.LastDelivered is { } delivered) data["lastDelivered"] = delivered;
        if (_status.LastRejected is { } rejected) data["lastRejected"] = rejected;
        if (_status.LastConfigured is { } configured) data["lastConfigured"] = configured;

        string name = _status.Name;
        // A failure reports what the registration says it should, so the application decides what a failing agent means
        // to its probe; a check run outside a registration reports Unhealthy.
        HealthStatus failure = context?.Registration?.FailureStatus ?? HealthStatus.Unhealthy;
        DateTimeOffset? since = _status.LastDelivered ?? _status.StartedAt;       // the last proof that the destination works
        bool silent = _status.Silence(_time) > StaleAfter;                         // on the monotonic clock: a wall step moves nothing

        if (_status.Fault is { } fault)
            return ReportAsync(new HealthCheckResult(failure, $"{name}: a loop is faulting ({ZabbixErrorType.Of(fault)})",
                ZabbixLoggableFailure.Of(fault, out _), data));
        if (silent && stored + held > 0)
            return ReportAsync(new HealthCheckResult(failure, $"{name}: {stored + held} value(s) waiting, nothing delivered since {since:u}", data: data));
        if (_status.IsAwaitingConfiguration)
            return ReportAsync(HealthCheckResult.Degraded($"{name}: no item list or configuration from the server since the start", data: data));
        if (_status.MaxItems is { } cap && stored >= cap * DegradedFillFraction)
            return ReportAsync(HealthCheckResult.Degraded($"{name}: store {stored}/{cap}", data: data));
        if (held > 0)
            return ReportAsync(HealthCheckResult.Degraded($"{name}: {held} value(s) held for another attempt", data: data));
        if (_status.LastRejected is { } refused && (_status.LastDelivered is not { } last || refused > last))
            return ReportAsync(HealthCheckResult.Degraded($"{name}: the destination rejected the last batch at {refused:u}", data: data));
        if (silent && _status.LastDelivered is null)
            return ReportAsync(HealthCheckResult.Degraded($"{name}: nothing delivered since the start at {since:u}", data: data));
        string refusedByServer = _status.FailedCount > 0 ? $", {_status.FailedCount} the server did not take" : string.Empty;
        return ReportAsync(HealthCheckResult.Healthy($"{name}: {_status.DeliveredCount} delivered{refusedByServer}, {stored} stored", data));
    }

    private static Task<HealthCheckResult> ReportAsync(HealthCheckResult result) => Task.FromResult(result);
}

/// <summary>
/// <see cref="ZabbixComponentHealthCheckOptions.StaleAfter"/> must be positive — not a <see cref="RangeAttribute"/> here
/// (its <c>Type, string, string</c> constructor needs a runtime <see cref="System.ComponentModel.TypeConverter"/> the
/// trimmer cannot see through, IL2026); a hand check is the trim-safe form of the same rule.
/// </summary>
internal sealed class ZabbixComponentHealthCheckStaleAfterValidator : IValidateOptions<ZabbixComponentHealthCheckOptions>
{
    public ValidateOptionsResult Validate(string? name, ZabbixComponentHealthCheckOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.StaleAfter > TimeSpan.Zero
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"{nameof(ZabbixComponentHealthCheckOptions.StaleAfter)} must be positive.");
    }
}
