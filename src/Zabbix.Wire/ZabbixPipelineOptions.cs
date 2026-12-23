// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using Community.Zabbix.Hosting;
using Polly;
using Polly.Retry;

namespace Community.Zabbix;

/// <summary>
/// Represents one of a component's resilience pipelines, the one for a <see cref="ZabbixConnectionRole"/>: how it retries a
/// failed attempt, and how long the attempts may take in all. <see cref="ZabbixResilienceOptions"/> holds one for each
/// role, with that role's defaults.
/// </summary>
/// <remarks>
/// An attempt is one walk of the destination's nodes, with the failover at connect, plus the request, the reply and its
/// parse. Which failures may be retried is decided first by the component's gate, which never sends a committed write
/// twice, and then by <see cref="Retry"/>'s <c>ShouldHandle</c>, so a <c>ShouldHandle</c> you set narrows the gate and
/// never widens it.
/// </remarks>
public sealed class ZabbixPipelineOptions : IValidatableObject
{
    // What Polly's timeout takes (TimeoutStrategyOptions.Timeout).
    private static readonly TimeSpan s_shortestTotal = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan s_longestTotal = TimeSpan.FromDays(1);

    // Every outcome: the gate alone decides until a caller narrows it. Polly's own default handles every exception but a
    // cancellation and no result, and a result is how a loop says to try again.
    private static readonly Func<RetryPredicateArguments<object>, ValueTask<bool>> s_everyOutcome = static _ => PredicateResult.True();

    /// <summary>
    /// Gets or sets the retry: how many retries, the delay before each, its backoff and jitter, and which outcomes it takes.
    /// Its <c>ShouldHandle</c> is <see langword="true"/> for every outcome unless you set it, so the component's gate decides
    /// what may be retried (<see cref="ZabbixResilienceOptions"/> says what each role's gate takes), and a
    /// <c>ShouldHandle</c> you set can only narrow that. To stop retrying, narrow it to nothing:
    /// <c>ShouldHandle = _ =&gt; PredicateResult.False()</c>. Polly refuses <c>MaxRetryAttempts = 0</c>.
    /// </summary>
    /// <value>Polly's defaults, with <c>ShouldHandle</c> as above, until <see cref="ZabbixResilienceOptions"/> sets the role's.</value>
    public RetryStrategyOptions Retry { get; set; } = new() { ShouldHandle = s_everyOutcome };

    /// <summary>
    /// Gets or sets how long the attempts and the delays between them may take in all: from 10 milliseconds to a day, or
    /// <see langword="null"/> for no limit. A call that runs out of it throws <see cref="TimeoutException"/>.
    /// </summary>
    public TimeSpan? TotalTimeout { get; set; }

    /// <inheritdoc/>
    /// <remarks>
    /// The pipeline is built once, so a retry Polly refuses fails here with Polly's reason; <see cref="TotalTimeout"/> is
    /// checked here, not by a <see cref="RangeAttribute"/>, because a range over a <see cref="TimeSpan"/> converts its bounds
    /// through a type converter, which is not trim-safe.
    /// </remarks>
    IEnumerable<ValidationResult> IValidatableObject.Validate(ValidationContext validationContext) => Failures();

    /// <summary>What <see cref="IValidatableObject.Validate"/> answers, without a context: what the roles' options ask of each.</summary>
    /// <returns>The failures, each naming its member.</returns>
    internal IEnumerable<ValidationResult> Failures()
    {
        if (TotalTimeout is { } total && (total < s_shortestTotal || total > s_longestTotal))
            yield return new ValidationResult($"TotalTimeout must be from 10 milliseconds to a day, as Polly's timeout takes it; it is {total}.", [nameof(TotalTimeout)]);
        else if (ZabbixPipelineFactory.Refusal(this) is { } reason)
            yield return new ValidationResult(reason, [nameof(Retry)]);
    }

    /// <summary>A role's defaults: exponential backoff with jitter, from <paramref name="delay"/>.</summary>
    /// <param name="maxRetryAttempts">How many retries; <see cref="int.MaxValue"/> for until it succeeds.</param>
    /// <param name="delay">The median delay before the first retry.</param>
    /// <param name="maxDelay">The longest delay; unbounded when <see langword="null"/>.</param>
    /// <param name="totalTimeout">How long it all may take; no limit when <see langword="null"/>.</param>
    /// <returns>The options.</returns>
    internal static ZabbixPipelineOptions Create(int maxRetryAttempts, TimeSpan delay, TimeSpan? maxDelay, TimeSpan? totalTimeout) => new()
    {
        Retry = new RetryStrategyOptions
        {
            MaxRetryAttempts = maxRetryAttempts,
            Delay = delay,
            MaxDelay = maxDelay,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            ShouldHandle = s_everyOutcome,
        },
        TotalTimeout = totalTimeout,
    };

    /// <summary>
    /// A copy that changes to these options don't reach: what a client built without a container keeps. A missing
    /// <see cref="Retry"/> is copied as a new one, as the client copies a missing <c>Connection</c>.
    /// </summary>
    /// <returns>The copy, with a copy of <see cref="Retry"/>.</returns>
    internal ZabbixPipelineOptions Clone() => new()
    {
        Retry = Retry is null ? new() { ShouldHandle = s_everyOutcome } : Copy(Retry),
        TotalTimeout = TotalTimeout,
    };

    private static RetryStrategyOptions Copy(RetryStrategyOptions retry) => new()
    {
        Name = retry.Name,
        MaxRetryAttempts = retry.MaxRetryAttempts,
        BackoffType = retry.BackoffType,
        UseJitter = retry.UseJitter,
        Delay = retry.Delay,
        MaxDelay = retry.MaxDelay,
        ShouldHandle = retry.ShouldHandle,
        DelayGenerator = retry.DelayGenerator,
        OnRetry = retry.OnRetry,
        Randomizer = retry.Randomizer,
    };
}
