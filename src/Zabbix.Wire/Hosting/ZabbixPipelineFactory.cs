// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using Polly;
using Polly.Retry;
using Polly.Telemetry;
using Polly.Timeout;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Watches one execution's retries: what a loop logs and reports when its pipeline is about to try again. An execution
/// carries its observer in its context (<see cref="ZabbixPipelineFactory.Observer"/>), so a pipeline the container shares
/// serves loops that each report their own.
/// </summary>
internal interface IZabbixRetryObserver
{
    /// <summary>The pipeline retries after <paramref name="arguments"/>' outcome, once its delay has passed.</summary>
    /// <param name="arguments">The outcome, the attempt and the delay.</param>
    void OnRetry(in OnRetryArguments<object> arguments);
}

/// <summary>
/// Builds one role's standard pipeline, the same way for a component a container registered and for one built with a
/// constructor (docs/adr/0014-connection-resilience.md, section 8): the total timeout outermost, then the retry, whose
/// <c>ShouldHandle</c> is the role's gate and then the caller's. What <c>AddResilience</c> adds goes after, inside the retry.
/// </summary>
internal static class ZabbixPipelineFactory
{
    /// <summary>Where an execution's context carries its <see cref="IZabbixRetryObserver"/>.</summary>
    public static readonly ResiliencePropertyKey<IZabbixRetryObserver> Observer = new("Zabbix.RetryObserver");

    /// <summary>
    /// Where an execution's context carries the least total timeout it needs: what one attempt may take, when that is
    /// longer than the role's total (a read from an agent given a long check timeout). The total stretches to it, so the
    /// attempt is never cut short; a longer total stays as it is.
    /// </summary>
    public static readonly ResiliencePropertyKey<TimeSpan> LeastTotal = new("Zabbix.LeastTotal");

    // Polly's names for the retry's events (Polly.Core, RetryConstants.OnRetryEvent and TelemetryUtil.ExecutionAttempt).
    private const string OnRetryEvent = "OnRetry";
    private const string ExecutionAttemptEvent = "ExecutionAttempt";

    /// <summary>Adds one role's standard strategies to <paramref name="builder"/>.</summary>
    /// <param name="builder">The pipeline's builder.</param>
    /// <param name="options">The role's options.</param>
    /// <param name="gate">What the role may retry, before the caller's <c>ShouldHandle</c> is asked.</param>
    public static void Configure(ResiliencePipelineBuilder builder, ZabbixPipelineOptions options, ZabbixRetryGate gate)
    {
        if (options.TotalTimeout is { } total)
            builder.AddTimeout(new TimeoutStrategyOptions { Timeout = total, TimeoutGenerator = arguments => new(Total(arguments.Context, total)) });
        builder.AddRetry(Gated(options.Retry, gate));
    }

    // The role's total, or the execution's least total when that is longer (LeastTotal).
    private static TimeSpan Total(ResilienceContext context, TimeSpan total)
        => context.Properties.TryGetValue(LeastTotal, out TimeSpan least) && least > total ? least : total;

    /// <summary>
    /// One role's pipeline for a caller that has no component: a send loop run on its own. It logs nowhere and reports to
    /// Polly's meter under <paramref name="name"/>.
    /// </summary>
    /// <param name="options">The role's options.</param>
    /// <param name="gate">What the role may retry.</param>
    /// <param name="time">The clock its delays run on.</param>
    /// <param name="name">The pipeline's name in its telemetry.</param>
    /// <returns>The pipeline.</returns>
    public static ResiliencePipeline Build(ZabbixPipelineOptions options, ZabbixRetryGate gate, TimeProvider time, string name)
    {
        var builder = new ResiliencePipelineBuilder { Name = name, TimeProvider = time };
        builder.ConfigureTelemetry(Telemetry(new TelemetryOptions()));
        Configure(builder, options, gate);
        return builder.Build();
    }

    /// <summary>
    /// Why Polly refuses <paramref name="options"/>, in one line; <see langword="null"/> when it takes them. The pipeline is
    /// built once, as the component builds it, so what fails here fails nowhere later.
    /// </summary>
    /// <param name="options">The role's options.</param>
    /// <returns>The reason, or <see langword="null"/>.</returns>
    public static string? Refusal(ZabbixPipelineOptions options)
    {
        if (options.Retry is null) return "Retry is required.";
        if (options.Retry.ShouldHandle is null) return "Retry.ShouldHandle is required: to stop retrying, narrow it to nothing, _ => PredicateResult.False().";
        try
        {
            var builder = new ResiliencePipelineBuilder();
            Configure(builder, options, static (in RetryPredicateArguments<object> _) => false);
            builder.Build();
            return null;
        }
        catch (ValidationException refused)
        {
            return string.Join(' ', refused.Message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
    }

    /// <summary>
    /// The telemetry a pipeline of a component reports with: the application's options, with the retry's own events (each
    /// attempt and each retry) logged at Debug, because the component logs what became of the request. The application's
    /// other pipelines keep its options as they are.
    /// </summary>
    /// <param name="application">The application's telemetry options, which are copied.</param>
    /// <returns>The options for a component's pipeline.</returns>
    public static TelemetryOptions Telemetry(TelemetryOptions application)
    {
        Func<SeverityProviderArguments, ResilienceEventSeverity>? applications = application.SeverityProvider;
        return new TelemetryOptions(application)
        {
            SeverityProvider = arguments => arguments.Event.EventName is OnRetryEvent or ExecutionAttemptEvent
                ? ResilienceEventSeverity.Debug
                : applications?.Invoke(arguments) ?? arguments.Event.Severity,
        };
    }

    // The caller's retry, with the gate in front of its ShouldHandle and the execution's observer in front of its OnRetry.
    // A missing ShouldHandle narrows nothing; the options' validation refuses it before a component runs (Refusal).
    private static RetryStrategyOptions Gated(RetryStrategyOptions caller, ZabbixRetryGate gate)
    {
        Func<RetryPredicateArguments<object>, ValueTask<bool>> narrowing = caller.ShouldHandle ?? (static _ => PredicateResult.True());
        Func<OnRetryArguments<object>, ValueTask>? onRetry = caller.OnRetry;
        return new RetryStrategyOptions
        {
            Name = caller.Name,
            MaxRetryAttempts = caller.MaxRetryAttempts,
            BackoffType = caller.BackoffType,
            UseJitter = caller.UseJitter,
            Delay = caller.Delay,
            MaxDelay = caller.MaxDelay,
            DelayGenerator = caller.DelayGenerator,
            Randomizer = caller.Randomizer,
            ShouldHandle = arguments => gate(arguments) ? narrowing(arguments) : PredicateResult.False(),
            OnRetry = arguments =>
            {
                if (arguments.Context.Properties.TryGetValue(Observer, out IZabbixRetryObserver? observer)) observer.OnRetry(arguments);
                return onRetry?.Invoke(arguments) ?? default;
            },
        };
    }
}
